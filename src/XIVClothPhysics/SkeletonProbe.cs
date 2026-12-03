using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace XIVClothPhysics;

// Only the exact Taiwan build reported by the tester is enabled.
// Layout reference: yanmucorp/FFXIVClientStructs e95eb0de74e54be840b15097ef65b6b252ba3c6f.
// No direct pointer dereference, native animation calls, sync calls, hooks or writes.
// ReadProcessMemory copies bounded snapshots of this process; it cannot guarantee a coherent animation frame.
internal sealed unsafe partial class SkeletonProbe {
    internal readonly record struct Bone(string Name,int Parent,Vector3 Position,Quaternion Rotation);
    public Bone[] Items {get;private set;}=Array.Empty<Bone>();
    public string Status {get;private set;}="Not sampled";
    public int PoseIndex {get;private set;}=-1;
    public double ElapsedMs {get;private set;}
    [DllImport("kernel32.dll")] static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool ReadProcessMemory(nint process,nint address,void* buffer,nuint size,out nuint bytesRead);
    static bool Read<T>(nint address,out T value) where T:unmanaged {
        value=default;if(address==0)return false;
        T local=default;
        if(!ReadProcessMemory(GetCurrentProcess(),address,&local,(nuint)sizeof(T),out var got)||got!=(nuint)sizeof(T))return false;
        value=local;return true;
    }
    static bool ArrayRead<T>(nint address,int count,out T[] values) where T:unmanaged {
        values=Array.Empty<T>();if(address==0||count<1||count>1024)return false;
        var temp=new T[count];nuint size=(nuint)(count*sizeof(T));
        fixed(T* p=temp)if(!ReadProcessMemory(GetCurrentProcess(),address,p,size,out var got)||got!=size)return false;
        values=temp;return true;
    }
    static bool NameRead(nint address,out string name){
        name="";if(address==0)return false;byte* bytes=stackalloc byte[96];
        if(!ReadProcessMemory(GetCurrentProcess(),address,bytes,96,out var got)||got!=96)return false;
        var span=new ReadOnlySpan<byte>(bytes,96);int end=span.IndexOf((byte)0);
        if(end<1)return false;name=Encoding.UTF8.GetString(span[..end]);return true;
    }
    public void Clear(string status="Not sampled"){Items=Array.Empty<Bone>();Status=status;PoseIndex=-1;ElapsedMs=0;}
    static bool Finite(Vector3 p)=>float.IsFinite(p.X)&&float.IsFinite(p.Y)&&float.IsFinite(p.Z);
    public void Sample(nint player){
        var start=Stopwatch.GetTimestamp();Clear("No synchronized base pose");
        try{
            if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16"){Clear("Unsupported Dalamud assembly; probe stopped");return;}
            if(!Read<GameObject>(player,out var obj)||obj.DrawObject==null){Clear("Draw object unavailable");return;}
            if(!Read<CharacterBase>((nint)obj.DrawObject,out var character)||character.Skeleton==null){Clear("Skeleton unavailable");return;}
            if(!Read<Skeleton>((nint)character.Skeleton,out var skeleton)||skeleton.PartialSkeletonCount<1||skeleton.PartialSkeletonCount>32||skeleton.PartialSkeletons==null){Clear("Invalid partial skeleton");return;}
            if(!Read<PartialSkeleton>((nint)skeleton.PartialSkeletons,out var partial)){Clear("Base partial unavailable");return;}
            var failures=new List<string>(4);
            for(int p=0;p<4;p++){
                // GetHavokPose only indexes the copied struct's fixed-size pointer array.
                nint address=(nint)partial.GetHavokPose(p);
                if(address==0){failures.Add($"P{p}: absent");continue;}
                if(!Read<hkaPose>(address,out var pose)){failures.Add($"P{p}: header unreadable");continue;}
                if(pose.Skeleton==null){failures.Add($"P{p}: rig absent");continue;}
                if(pose.ModelInSync==0){failures.Add($"P{p}: model not synchronized");continue;}
                if(!Read<hkaSkeleton>((nint)pose.Skeleton,out var rig)){failures.Add($"P{p}: rig unreadable");continue;}
                int count=rig.Bones.Length;
                if(count<1||count>1024||rig.ParentIndices.Length!=count||pose.ModelPose.Length!=count){failures.Add($"P{p}: length mismatch ({count}/{rig.ParentIndices.Length}/{pose.ModelPose.Length})");continue;}
                if(rig.Bones.Capacity<count||rig.ParentIndices.Capacity<count||pose.ModelPose.Capacity<count){failures.Add($"P{p}: capacity mismatch");continue;}
                if(!ArrayRead<hkaBone>((nint)rig.Bones.Data,count,out var names)||
                   !ArrayRead<short>((nint)rig.ParentIndices.Data,count,out var parents)||
                   !ArrayRead<hkQsTransformf>((nint)pose.ModelPose.Data,count,out var transforms)){failures.Add($"P{p}: array read failed");continue;}
                var output=new Bone[count];bool valid=true;string invalidReason="";
                for(int i=0;i<count;i++){
                    var t=transforms[i];var pos=new Vector3(t.Translation.X,t.Translation.Y,t.Translation.Z);
                    var rot=new Quaternion(t.Rotation.X,t.Rotation.Y,t.Rotation.Z,t.Rotation.W);
                    float len=rot.LengthSquared();int parent=parents[i];
                    if(!Finite(pos)||pos.LengthSquared()>10000||!float.IsFinite(len)||len<.25f||len>4f||parent<-1||parent>=count||parent==i){valid=false;invalidReason=$"invalid transform/parent at bone {i}";break;}
                    var nameAddress=(nint)((nuint)names[i].Name.StringAndFlag & ~(nuint)1);
                    if(!NameRead(nameAddress,out var name)){valid=false;invalidReason=$"name unreadable at bone {i}";break;}
                    output[i]=new(name,parent,pos,Quaternion.Normalize(rot));
                }
                if(!valid){failures.Add($"P{p}: {invalidReason}");continue;}
                if(!output.Any(b=>b.Name=="n_root"||b.Name=="j_kosi")){failures.Add($"P{p}: root missing");continue;}
                // Verify pointers and sync state once more. This is not an atomic render-thread snapshot.
                if(!Read<GameObject>(player,out var after)||after.DrawObject!=obj.DrawObject||
                   !Read<CharacterBase>((nint)after.DrawObject,out var chAfter)||chAfter.Skeleton!=character.Skeleton||
                   !Read<hkaPose>(address,out var poseAfter)||poseAfter.ModelInSync==0||poseAfter.Skeleton!=pose.Skeleton||poseAfter.ModelPose.Data!=pose.ModelPose.Data){failures.Add($"P{p}: identity/sync changed during read");continue;}
                Items=output;PoseIndex=p;Status="Synchronized base model-space snapshot";return;
            }
            Status=string.Join(" | ",failures);
        }catch(Exception ex){Clear("Probe skipped: "+ex.GetType().Name);}
        finally{ElapsedMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;}
    }
}
