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
    // Deliberately limited diagnostic. Framework.Update is NOT a verified post-animation hook.
    // No changes to native sync flags, local pose, orientation, scale, game files or equipment.
    internal sealed class WritebackProbe {
        [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
        static extern bool WriteProcessMemory(nint process,nint address,void* buffer,nuint size,out nuint bytesWritten);
        readonly record struct Identity(nint Player,nint Draw,nint Skeleton,nint Pose,nint Data);
        readonly record struct Target(nint Address,int Side,string Name);
        readonly record struct Applied(nint Address,float Original,float Written);
        internal readonly record struct Reading(string Name,float Before,float Target,float After,float? NextDifference);
        readonly Dictionary<nint,float> baselines=new();
        readonly List<Reading> readings=new();
        public IReadOnlyList<Reading> Readings=>readings;
        public int ReadbackMatches {get;private set;}
        public int ReadbackMisses {get;private set;}
        public int NextMatches {get;private set;}
        public int NextChanged {get;private set;}
        int selectedSide;
        float fixedAmplitude;
        const float Epsilon=.0001f;
        Identity identity;
        readonly List<Applied> previous=new();
        bool requested;
        double began=-1;
        public bool Active=>requested;
        public string Status {get;private set;}="Idle - no writes";
        public int Writes {get;private set;}
        public ushort TopId {get;private set;}
        public ushort RaceId {get;private set;}
        public void Start(int side,float amplitude){
            if(requested||!float.IsFinite(amplitude)||side<0||side>2)return;
            selectedSide=side;fixedAmplitude=Math.Clamp(amplitude,.005f,.05f);
            requested=true;began=-1;Writes=ReadbackMatches=ReadbackMisses=NextMatches=NextChanged=0;
            baselines.Clear();readings.Clear();Status="Requested; checking target";
        }
        static bool Write(nint address,float v){
            if(!float.IsFinite(v))return false;
            return WriteProcessMemory(GetCurrentProcess(),address,&v,(nuint)sizeof(float),out var got)&&got==(nuint)sizeof(float);
        }
        bool Resolve(nint player,out Identity id,out Target[] targets){
            id=default;targets=Array.Empty<Target>();TopId=RaceId=0;
            if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16")return false;
            if(!Read<GameObject>(player,out var obj)||obj.DrawObject==null)return false;
            nint draw=(nint)obj.DrawObject;
            if(!Read<Human>(draw,out var human))return false;
            TopId=human.Top.Id;RaceId=human.RaceSexId;
            if(TopId!=6162||RaceId!=1401||human.SlotNeedsUpdateBitfield!=0)return false;
            if(!Read<CharacterBase>(draw,out var ch)||ch.Skeleton==null)return false;
            if(!Read<Skeleton>((nint)ch.Skeleton,out var sk)||sk.PartialSkeletonCount<1||sk.PartialSkeletonCount>32||sk.PartialSkeletons==null)return false;
            if(!Read<PartialSkeleton>((nint)sk.PartialSkeletons,out var partial))return false;
            nint poseAddress=(nint)partial.GetHavokPose(0);
            if(!Read<hkaPose>(poseAddress,out var pose)||pose.Skeleton==null||pose.ModelInSync==0)return false;
            if(!Read<hkaSkeleton>((nint)pose.Skeleton,out var rig))return false;
            int count=rig.Bones.Length;
            if(count<1||count>1024||rig.ParentIndices.Length!=count||pose.ModelPose.Length!=count||rig.Bones.Capacity<count||rig.ParentIndices.Capacity<count||pose.ModelPose.Capacity<count)return false;
            if(!ArrayRead<hkaBone>((nint)rig.Bones.Data,count,out var rawNames)||!ArrayRead<short>((nint)rig.ParentIndices.Data,count,out var parents)||!ArrayRead<hkQsTransformf>((nint)pose.ModelPose.Data,count,out var transforms))return false;
            var names=new string[count];
            for(int i=0;i<count;i++){
                if(!NameRead((nint)((nuint)rawNames[i].Name.StringAndFlag & ~(nuint)1),out var name))return false;
                names[i]=name;
            }
            var list=new List<Target>();
            foreach(var suffix in new[]{"_l","_r"}){
                int a=Array.IndexOf(names,"j_sk_f_a"+suffix),b=Array.IndexOf(names,"j_sk_f_b"+suffix),c=Array.IndexOf(names,"j_sk_f_c"+suffix);
                if(a<0||b<0||c<0||parents[b]!=a||parents[c]!=b)return false;
                // Refuse to move a chain with other descendants; no accidental partial hierarchy edit.
                for(int i=0;i<count;i++)if((parents[i]==b&&i!=c)||parents[i]==c)return false;
                foreach(int i in new[]{b,c}){
                    var t=transforms[i].Translation;var v=new Vector3(t.X,t.Y,t.Z);
                    if(!Finite(v)||v.LengthSquared()>100)return false;
                    list.Add(new((nint)(pose.ModelPose.Data+i),suffix=="_l"?1:-1,names[i]));
                }
            }
            id=new(player,draw,(nint)ch.Skeleton,poseAddress,(nint)pose.ModelPose.Data);
            if(!Current(id))return false;
            targets=list.ToArray();return true;
        }
        static bool Current(Identity id){
            if(!Read<GameObject>(id.Player,out var obj)||(nint)obj.DrawObject!=id.Draw)return false;
            if(!Read<Human>(id.Draw,out var h)||h.Top.Id!=6162||h.RaceSexId!=1401||h.SlotNeedsUpdateBitfield!=0)return false;
            if(!Read<CharacterBase>(id.Draw,out var ch)||(nint)ch.Skeleton!=id.Skeleton)return false;
            if(!Read<Skeleton>(id.Skeleton,out var sk)||sk.PartialSkeletonCount<1||sk.PartialSkeletonCount>32||sk.PartialSkeletons==null)return false;
            if(!Read<PartialSkeleton>((nint)sk.PartialSkeletons,out var partial)||(nint)partial.GetHavokPose(0)!=id.Pose)return false;
            return Read<hkaPose>(id.Pose,out var p)&&p.ModelInSync!=0&&(nint)p.ModelPose.Data==id.Data&&p.ModelPose.Length>0&&p.ModelPose.Length<=1024;
        }
        public void Stop(nint player){
            if(!requested&&previous.Count==0)return;
            requested=false;began=-1;
            bool restored=true;
            try{
                if(previous.Count>0){
                    // Restore only the still-identical values on the still-identical live pose.
                    if(player!=identity.Player||!Resolve(player,out var current,out var targets)||current!=identity)restored=false;
                    else foreach(var a in previous){
                        if(!targets.Any(t=>t.Address==a.Address)||!Current(identity)||!Read<float>(a.Address,out var v)){restored=false;continue;}
                        if(v==a.Written&&!Write(a.Address,a.Original))restored=false;
                    }
                }
            }catch{restored=false;}
            finally{previous.Clear();baselines.Clear();identity=default;Status=restored?"Stopped; matching values restored or animation already replaced them":"Stopped; redraw/relog recommended (pose changed or restore unavailable)";}
        }
        public void Tick(nint player,double now){
            if(!requested)return;
            try{
                if(!Resolve(player,out var current,out var allTargets)){
                    Stop(player);Status="Blocked: outfit/race/pose/chain check failed; redraw if needed";return;
                }
                if(began<0){began=now;identity=current;}
                if(current!=identity||now-began>=4){Stop(player);return;}
                var targets=allTargets.Where(t=>selectedSide==0||(selectedSide==1?t.Side==1:t.Side==-1)).ToArray();
                var next=new List<(Target Target,Applied Value,float Before,float? NextDifference)>();
                // Fixed model-space X target anchored to the first sample. No sine wave or accumulating offset.
                foreach(var t in targets){
                    if(!Read<float>(t.Address,out var observed)||!float.IsFinite(observed)||MathF.Abs(observed)>10){Stop(player);return;}
                    if(!baselines.TryGetValue(t.Address,out var baseline)){baseline=observed;baselines.Add(t.Address,baseline);}
                    var last=previous.FindIndex(a=>a.Address==t.Address);
                    float? diff=last>=0?observed-previous[last].Written:null;
                    if(diff.HasValue){if(MathF.Abs(diff.Value)<=Epsilon)NextMatches++;else NextChanged++;}
                    float original=last>=0&&observed==previous[last].Written?previous[last].Original:observed;
                    float goal=baseline+t.Side*fixedAmplitude;
                    if(MathF.Abs(goal-observed)>.075f){Stop(player);Status="Stopped: pose moved too far; stand still and retry";return;}
                    next.Add((t,new(t.Address,original,goal),observed,diff));
                }
                readings.Clear();
                foreach(var n in next){
                    var a=n.Value;
                    int index=previous.FindIndex(p=>p.Address==a.Address);
                    if(!Current(identity)||!Read<float>(a.Address,out var observed)||observed!=n.Before){
                        Stop(player);Status="Stopped: pose changed during write; redraw if needed";return;
                    }
                    // Change X only; leave current Y/Z and quaternion untouched.
                    if(!Write(a.Address,a.Written)){
                        Stop(player);Status="Stopped: write failed; redraw if needed";return;
                    }
                    if(index<0)previous.Add(a);else previous[index]=a;Writes++;
                    if(!Current(identity)||!Read<float>(a.Address,out var after)||!float.IsFinite(after)){
                        ReadbackMisses++;Stop(player);Status="Stopped: readback unavailable; redraw if needed";return;
                    }
                    if(MathF.Abs(after-a.Written)<=Epsilon)ReadbackMatches++;else ReadbackMisses++;
                    readings.Add(new(n.Target.Name,n.Before,a.Written,after,n.NextDifference));
                }
                Status=$"Fixed X probe: {4-(now-began):F1}s | {fixedAmplitude*1000:F0} mm";
            }catch(Exception ex){Stop(player);Status="Probe stopped: "+ex.GetType().Name+"; redraw if needed";}
        }
    }
}
