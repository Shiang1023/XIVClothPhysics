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
    public GarmentSkinning.BonePose[] SkinReference {get;private set;}=[];
    public GarmentSkinning.BonePose[] SkinCurrent {get;private set;}=[];
    public GarmentPoseTimeline.SceneFrame? Scene {get;private set;}
    public string SkinStatus {get;private set;}="Not sampled";
    public Bone[] Items {get;private set;}=Array.Empty<Bone>();
    public string Status {get;private set;}="Not sampled";
    public int PoseIndex {get;private set;}=-1;
    public string Space {get;private set;}="None";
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
    public void Clear(string status="Not sampled"){Scene=null;Items=Array.Empty<Bone>();SkinReference=[];SkinCurrent=[];SkinStatus="Not sampled";Status=status;PoseIndex=-1;Space="None";ElapsedMs=0;}
    static bool Finite(Vector3 p)=>float.IsFinite(p.X)&&float.IsFinite(p.Y)&&float.IsFinite(p.Z);
    // Snapshot just the base-partial pose addresses for matching native callbacks.
    internal static nint[] BasePoseAddresses(nint player){
        if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16")return Array.Empty<nint>();
        if(!Read<GameObject>(player,out var obj)||obj.DrawObject==null||
           !Read<CharacterBase>((nint)obj.DrawObject,out var ch)||ch.Skeleton==null||
           !Read<Skeleton>((nint)ch.Skeleton,out var sk)||sk.PartialSkeletonCount<1||sk.PartialSkeletonCount>32||sk.PartialSkeletons==null||
           !Read<PartialSkeleton>((nint)sk.PartialSkeletons,out var partial))return Array.Empty<nint>();
        var result=new List<nint>(4);
        for(int i=0;i<4;i++){nint p=(nint)partial.GetHavokPose(i);if(p!=0)result.Add(p);}
        return result.ToArray();
    }
    // 0.5.73: bones that only exist in the other partial skeletons (an outfit's
    // own extra skeleton such as j_ex_top_*, hair, face) are appended. A bone
    // that repeats a name already present (the partial's attachment bone) is
    // mapped onto the existing one, so its children hang off the base skeleton.
    // Partial model poses share the character's model space.
    string AppendPartials(Skeleton skeleton,int p,bool local,ref Bone[] output){
        int partialCount=skeleton.PartialSkeletonCount;
        if(partialCount<2||!ArrayRead<PartialSkeleton>((nint)skeleton.PartialSkeletons,partialCount,out var partials))return "";
        var bones=new List<Bone>(output);var names=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<output.Length;i++)names.TryAdd(output[i].Name,i);
        bool skin=SkinReference.Length==output.Length&&SkinCurrent.Length==output.Length;
        var refs=skin?new List<GarmentSkinning.BonePose>(SkinReference):null;var cur=skin?new List<GarmentSkinning.BonePose>(SkinCurrent):null;
        int added=0,used=0;
        for(int s=1;s<partials.Length;s++){
            nint address=(nint)partials[s].GetHavokPose(p);if(address==0)address=(nint)partials[s].GetHavokPose(0);
            if(address==0||!Read<hkaPose>(address,out var pose)||pose.Skeleton==null)continue;
            if(local?pose.LocalInSync==0:pose.ModelInSync==0)continue;
            var buffer=local?pose.LocalPose:pose.ModelPose;
            if(!Read<hkaSkeleton>((nint)pose.Skeleton,out var rig))continue;
            int count=rig.Bones.Length;
            if(count<1||count>512||rig.ParentIndices.Length!=count||buffer.Length!=count||bones.Count+count>1024)continue;
            if(!ArrayRead<hkaBone>((nint)rig.Bones.Data,count,out var rigNames)||!ArrayRead<short>((nint)rig.ParentIndices.Data,count,out var parents)||
               !ArrayRead<hkQsTransformf>((nint)buffer.Data,count,out var transforms))continue;
            hkQsTransformf[] reference=[];
            if(skin&&(rig.ReferencePose.Length!=count||!ArrayRead<hkQsTransformf>((nint)rig.ReferencePose.Data,count,out reference)))continue;
            var partNames=new string[count];bool ok=true;
            for(int i=0;i<count&&ok;i++){
                var nameAddress=(nint)((nuint)rigNames[i].Name.StringAndFlag & ~(nuint)1);
                ok=NameRead(nameAddress,out partNames[i])&&parents[i]>=-1&&parents[i]<count&&parents[i]!=i;
                var t=transforms[i];var q=new Quaternion(t.Rotation.X,t.Rotation.Y,t.Rotation.Z,t.Rotation.W);
                ok&=Finite(new(t.Translation.X,t.Translation.Y,t.Translation.Z))&&q.LengthSquared() is >.25f and <4f;
                if(skin&&ok){var r=reference[i];var rq=new Quaternion(r.Rotation.X,r.Rotation.Y,r.Rotation.Z,r.Rotation.W);ok=rq.LengthSquared() is >.25f and <4f;}
            }
            if(!ok)continue;
            var map=new int[count];int next=bones.Count;var fresh=new bool[count];
            for(int i=0;i<count;i++){if(names.TryGetValue(partNames[i],out int e))map[i]=e;else{map[i]=next++;fresh[i]=true;}}
            if(!fresh.Any(x=>x))continue;
            used++;
            for(int i=0;i<count;i++){
                if(!fresh[i])continue;
                int parent=parents[i]<0?-1:map[parents[i]];
                var t=transforms[i];var pos=new Vector3(t.Translation.X,t.Translation.Y,t.Translation.Z);
                var rot=Quaternion.Normalize(new Quaternion(t.Rotation.X,t.Rotation.Y,t.Rotation.Z,t.Rotation.W));
                bones.Add(new(partNames[i],parent,pos,rot));names[partNames[i]]=map[i];added++;
                if(skin){
                    var r=reference[i];
                    refs!.Add(new(partNames[i],parent,new(r.Translation.X,r.Translation.Y,r.Translation.Z),Quaternion.Normalize(new Quaternion(r.Rotation.X,r.Rotation.Y,r.Rotation.Z,r.Rotation.W)),new(r.Scale.X,r.Scale.Y,r.Scale.Z)));
                    cur!.Add(new(partNames[i],parent,pos,rot,new(t.Scale.X,t.Scale.Y,t.Scale.Z)));
                }
            }
        }
        if(added==0)return "";
        output=bones.ToArray();
        if(skin){SkinReference=refs!.ToArray();SkinCurrent=cur!.ToArray();}
        return $" | +{added} bones from {used} partial skeleton(s)";
    }
    public void Sample(nint player,nint expectedPose=0,bool allowLocal=false,bool includeSkin=false){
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
                if(expectedPose!=0&&address!=expectedPose)continue;
                if(address==0){failures.Add($"P{p}: absent");continue;}
                if(!Read<hkaPose>(address,out var pose)){failures.Add($"P{p}: header unreadable");continue;}
                if(pose.Skeleton==null){failures.Add($"P{p}: rig absent");continue;}
                bool local=pose.ModelInSync==0&&allowLocal&&pose.LocalInSync!=0;
                if(pose.ModelInSync==0&&!local){failures.Add($"P{p}: model sync={pose.ModelInSync}, local sync={pose.LocalInSync}");continue;}
                var buffer=local?pose.LocalPose:pose.ModelPose;
                if(!Read<hkaSkeleton>((nint)pose.Skeleton,out var rig)){failures.Add($"P{p}: rig unreadable");continue;}
                int count=rig.Bones.Length;
                if(count<1||count>1024||rig.ParentIndices.Length!=count||buffer.Length!=count){failures.Add($"P{p}: length mismatch ({count}/{rig.ParentIndices.Length}/{buffer.Length})");continue;}
                if(rig.Bones.Capacity<count||rig.ParentIndices.Capacity<count||buffer.Capacity<count){failures.Add($"P{p}: capacity mismatch");continue;}
                if(!ArrayRead<hkaBone>((nint)rig.Bones.Data,count,out var names)||
                   !ArrayRead<short>((nint)rig.ParentIndices.Data,count,out var parents)||
                   !ArrayRead<hkQsTransformf>((nint)buffer.Data,count,out var transforms)){failures.Add($"P{p}: array read failed");continue;}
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
                   !Read<hkaPose>(address,out var poseAfter)||(local?poseAfter.LocalInSync:poseAfter.ModelInSync)==0||poseAfter.Skeleton!=pose.Skeleton||(local?poseAfter.LocalPose.Data:poseAfter.ModelPose.Data)!=buffer.Data){failures.Add($"P{p}: identity/sync changed during read");continue;}
                if(includeSkin&&!local){
                    try{
                        if(rig.ReferencePose.Length!=count||rig.ReferencePose.Capacity<count||
                           !ArrayRead<hkQsTransformf>((nint)rig.ReferencePose.Data,count,out var reference))
                            throw new ArgumentException("ReferencePose missing or size mismatch");
                        GarmentSkinning.BonePose Convert(int i,hkQsTransformf t){
                            var pos=new Vector3(t.Translation.X,t.Translation.Y,t.Translation.Z);
                            var rot=new Quaternion(t.Rotation.X,t.Rotation.Y,t.Rotation.Z,t.Rotation.W);
                            var scale=new Vector3(t.Scale.X,t.Scale.Y,t.Scale.Z);
                            if(!float.IsFinite(rot.LengthSquared())||rot.LengthSquared()<.25f||rot.LengthSquared()>4)throw new ArgumentException("Invalid reference rotation");
                            return new(output[i].Name,parents[i],pos,Quaternion.Normalize(rot),scale);
                        }
                        var refs=new GarmentSkinning.BonePose[count];var current=new GarmentSkinning.BonePose[count];
                        for(int i=0;i<count;i++){refs[i]=Convert(i,reference[i]);current[i]=Convert(i,transforms[i]);}
                        if(!Read<hkaSkeleton>((nint)pose.Skeleton,out var rigAfter)||rigAfter.ReferencePose.Data!=rig.ReferencePose.Data||
                           !Read<hkaPose>(address,out var skinAfter)||skinAfter.Skeleton!=pose.Skeleton||skinAfter.ModelInSync==0||skinAfter.ModelPose.Data!=buffer.Data)
                            throw new ArgumentException("Skin snapshot identity changed");
                        SkinReference=refs;SkinCurrent=current;SkinStatus="Reference-local and current-model transforms sampled";
                    }catch(Exception ex){SkinReference=[];SkinCurrent=[];SkinStatus=ex.Message;}
                }
                string partialNote=AppendPartials(skeleton,p,local,ref output);
                var root=skeleton.Transform;
                var scene=new GarmentPoseTimeline.SceneFrame(new(root.Position.X,root.Position.Y,root.Position.Z),
                    new(root.Rotation.X,root.Rotation.Y,root.Rotation.Z,root.Rotation.W),new(root.Scale.X,root.Scale.Y,root.Scale.Z));
                Scene=scene.Valid?scene:null;
                Items=output;PoseIndex=p;Space=local?"Local":"Model";Status=$"Synchronized base {Space} snapshot (model={pose.ModelInSync}, local={pose.LocalInSync}){partialNote}";return;
            }
            Status=failures.Count==0?"Expected pose not in current base partial":string.Join(" | ",failures);
        }catch(Exception ex){Clear("Probe skipped: "+ex.GetType().Name);}
        finally{ElapsedMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;}
    }
}
