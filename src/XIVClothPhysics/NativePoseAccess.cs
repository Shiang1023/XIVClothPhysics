using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace XIVClothPhysics;

internal sealed unsafe partial class SkeletonProbe {
    // Bounded copy checks are not a native lifetime lock. Only edit a naturally synchronized model buffer.
    internal sealed record WriteTarget(nint Player,nint Draw,nint Skeleton,nint Pose,nint Rig,nint Data,int Count,int A,int B,int C,int Side);
    internal static bool TryWriteTarget(nint player,int side,out WriteTarget? target){
        target=null;
        if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16"||side<0||side>1)return false;
        if(!Read<GameObject>(player,out var obj)||obj.DrawObject==null)return false;
        nint draw=(nint)obj.DrawObject;
        if(!Read<Human>(draw,out var human)||human.Top.Id!=6162||human.RaceSexId!=1401||human.SlotNeedsUpdateBitfield!=0)return false;
        if(!Read<CharacterBase>(draw,out var ch)||ch.Skeleton==null)return false;
        if(!Read<Skeleton>((nint)ch.Skeleton,out var sk)||sk.PartialSkeletonCount<1||sk.PartialSkeletonCount>32||sk.PartialSkeletons==null)return false;
        if(!Read<PartialSkeleton>((nint)sk.PartialSkeletons,out var partial))return false;
        nint poseAddr=(nint)partial.GetHavokPose(0);
        if(!Read<hkaPose>(poseAddr,out var pose)||pose.Skeleton==null)return false;
        if(!Read<hkaSkeleton>((nint)pose.Skeleton,out var rig))return false;
        int n=rig.Bones.Length;
        if(n<1||n>1024||rig.ParentIndices.Length!=n||pose.ModelPose.Length!=n||pose.LocalPose.Length!=n||
           rig.Bones.Capacity<n||rig.ParentIndices.Capacity<n||pose.ModelPose.Capacity<n||pose.LocalPose.Capacity<n||
           pose.ModelPose.Data==null||pose.LocalPose.Data==null)return false;
        if(!ArrayRead<hkaBone>((nint)rig.Bones.Data,n,out var raw)||!ArrayRead<short>((nint)rig.ParentIndices.Data,n,out var parents))return false;
        string suffix=side==0?"_l":"_r";
        int a=-1,b=-1,c=-1;
        for(int i=0;i<n;i++){
            if(!NameRead((nint)((nuint)raw[i].Name.StringAndFlag&~(nuint)1),out var name))return false;
            if(name=="j_sk_f_a"+suffix){if(a>=0)return false;a=i;}
            if(name=="j_sk_f_b"+suffix){if(b>=0)return false;b=i;}
            if(name=="j_sk_f_c"+suffix){if(c>=0)return false;c=i;}
        }
        if(a<0||b<0||c<0||parents[b]!=a||parents[c]!=b)return false;
        for(int i=0;i<n;i++)if((parents[i]==a&&i!=b)||(parents[i]==b&&i!=c)||parents[i]==c)return false;
        target=new(player,draw,(nint)ch.Skeleton,poseAddr,(nint)pose.Skeleton,(nint)pose.ModelPose.Data,n,a,b,c,side);
        return CurrentWriteTarget(target);
    }
    internal enum TargetState { Ready, Unsynchronized, Invalid }
    internal static bool CurrentWriteTarget(WriteTarget t)=>InspectTarget(t,out _)==TargetState.Ready;
    internal static TargetState InspectTarget(WriteTarget t,out string reason){
        reason="Player/draw identity changed";
        if(!Read<GameObject>(t.Player,out var obj)||(nint)obj.DrawObject!=t.Draw)return TargetState.Invalid;
        reason="Outfit/race/slot update check failed";
        if(!Read<Human>(t.Draw,out var h)||h.Top.Id!=6162||h.RaceSexId!=1401||h.SlotNeedsUpdateBitfield!=0)return TargetState.Invalid;
        reason="Skeleton identity changed";
        if(!Read<CharacterBase>(t.Draw,out var ch)||(nint)ch.Skeleton!=t.Skeleton)return TargetState.Invalid;
        reason="Partial skeleton unavailable";
        if(!Read<Skeleton>(t.Skeleton,out var sk)||sk.PartialSkeletonCount<1||sk.PartialSkeletonCount>32||sk.PartialSkeletons==null)return TargetState.Invalid;
        reason="Pose 0 identity changed";
        if(!Read<PartialSkeleton>((nint)sk.PartialSkeletons,out var part)||(nint)part.GetHavokPose(0)!=t.Pose)return TargetState.Invalid;
        reason="Pose header/rig/buffer identity or length changed";
        if(!Read<hkaPose>(t.Pose,out var pose)||(nint)pose.Skeleton!=t.Rig||(nint)pose.ModelPose.Data!=t.Data||
           pose.ModelPose.Length!=t.Count||pose.ModelPose.Capacity<t.Count||pose.LocalPose.Data==null||
           pose.LocalPose.Length!=t.Count||pose.LocalPose.Capacity<t.Count)return TargetState.Invalid;
        reason=$"Model sync={pose.ModelInSync}; Local sync={pose.LocalInSync}";
        return pose.LocalInSync!=0||pose.ModelInSync!=0?TargetState.Ready:TargetState.Unsynchronized;
    }
    [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool WriteProcessMemory(nint process,nint address,void* buffer,nuint size,out nuint bytesWritten);
    internal static bool TrySyncFlags(WriteTarget t,out byte model,out byte local){
        model=local=0;
        if(!Read<hkaPose>(t.Pose,out var p)||(nint)p.Skeleton!=t.Rig||
           (nint)p.ModelPose.Data!=t.Data||p.ModelPose.Length!=t.Count||p.ModelPose.Capacity<t.Count)return false;
        model=p.ModelInSync;local=p.LocalInSync;return true;
    }
    static bool ModelReady(WriteTarget t)=>CurrentWriteTarget(t)&&TrySyncFlags(t,out var m,out _)&&m!=0;
    internal static bool TryAccessAxis(WriteTarget t,int bone,int axis,out nint address,out float x){
        address=0;x=0;
        if((bone!=t.A&&bone!=t.B)||axis<0||axis>2||!ModelReady(t))return false;
        address=(nint)((hkQsTransformf*)t.Data+bone)+axis*sizeof(float);
        return Read<float>(address,out x)&&float.IsFinite(x)&&MathF.Abs(x)<10;
    }
    internal static bool TryWriteAxis(WriteTarget t,nint address,int axis,float value,out float after,out byte model,out byte local){
        after=0;model=local=0;
        if(!float.IsFinite(value)||MathF.Abs(value)>10||!ModelReady(t)||
           (axis<0||axis>2||(address!=(nint)((hkQsTransformf*)t.Data+t.A)+axis*sizeof(float)&&address!=(nint)((hkQsTransformf*)t.Data+t.B)+axis*sizeof(float))))return false;
        if(!WriteProcessMemory(GetCurrentProcess(),address,&value,(nuint)sizeof(float),out var got)||got!=(nuint)sizeof(float))return false;
        if(!ModelReady(t)||!Read<float>(address,out after)||!float.IsFinite(after)||!Read<hkaPose>(t.Pose,out var pose))return false;
        model=pose.ModelInSync;local=pose.LocalInSync;return true;
    }
}
