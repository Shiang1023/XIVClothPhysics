using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using Dalamud.Game.ClientState.Objects.Types;

namespace XIVClothPhysics;

// Adapter for the public managed types of the Taiwan API13 Brio build.
// Brio consumes model-space translation deltas in its own posing interval.
internal sealed class BrioSkirtLayer : IDisposable {
    readonly object gate=new();
    readonly object skeletonService,manager,entityId;
    readonly MethodInfo getEntity,getCapability,clone,getBonePose,apply;
    readonly PropertyInfo poseInfo,identity;
    readonly FieldInfo translation,actorObject;
    readonly FieldInfo? rotationField;
    readonly Type boneIdType;
    readonly object slot,none,position,disabled,noMirror;
    readonly object? positionRotation;
    readonly EventInfo start,end;
    readonly Delegate startHandler,endHandler;
    readonly GarmentActorKey key;
    readonly Func<bool> validActor;
    readonly Dictionary<string,object> boneIds=new();
    Dictionary<string,Vector3> offsets=new();
    // 0.5.41: optional per-bone rotation (model space, about the bone head) and
    // the bone's current model rotation, for the local-space conversion.
    Dictionary<string,(Quaternion Delta,Quaternion Bone)> rotations=new();
    readonly Dictionary<string,Quaternion> appliedRotations=new();
    public bool LocalRotation {get;set;}
    public bool RotationSupported=>rotationField!=null&&positionRotation!=null;
    long updated,lastFrame;
    readonly Dictionary<string,Vector3> appliedOffsets=new();
    object? capability,original,shadow;
    bool disposed;
    public string? Error {get;private set;}
    public int Frames {get;private set;}
    // Fade to zero over the filter instead of dropping offsets when the actor
    // check fails for a frame.
    public bool FadeOnInvalid {get;set;}
    public Dictionary<string,Vector3> AppliedSnapshot(){lock(gate)return new(appliedOffsets);}
    public Dictionary<string,Quaternion> AppliedRotationSnapshot(){lock(gate)return new(appliedRotations);}

    public BrioSkirtLayer(IGameObject actor,GarmentActorKey key,Func<bool> validActor){
        this.key=key;this.validActor=validActor;
        var asm=AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a=>a.GetName().Name=="Brio")
            ??throw new InvalidOperationException("找不到已載入的 Brio");
        Type TypeOf(string name)=>asm.GetType("Brio."+name,true)!;
        object Service(Type type){
            object?[] args=[null];
            if(!(bool)TypeOf("Brio").GetMethod("TryGetService")!.MakeGenericMethod(type).Invoke(null,args)!||args[0]==null)
                throw new InvalidOperationException("Brio service unavailable");
            return args[0]!;
        }
        var serviceType=TypeOf("Game.Posing.SkeletonService");
        skeletonService=Service(serviceType);
        var managerType=TypeOf("Entities.EntityManager");
        manager=Service(managerType);
        entityId=Activator.CreateInstance(TypeOf("Entities.Core.EntityId"),actor)!;
        getEntity=managerType.GetMethods().Single(m=>m.Name=="GetEntity"&&!m.IsGenericMethod&&m.GetParameters().Length==1);
        var capType=TypeOf("Capabilities.Posing.SkeletonPosingCapability");
        getCapability=TypeOf("Entities.Core.Entity").GetMethods().Single(m=>m.Name=="GetCapability"&&m.IsGenericMethod&&m.GetParameters().Length==0).MakeGenericMethod(capType);
        actorObject=TypeOf("Entities.Actor.ActorEntity").GetField("GameObject")!;
        poseInfo=capType.GetProperty("PoseInfo")!;
        clone=poseInfo.PropertyType.GetMethod("Clone")!;
        boneIdType=TypeOf("Game.Posing.BonePoseInfoId");
        getBonePose=poseInfo.PropertyType.GetMethod("GetPoseInfo",[boneIdType])!;
        apply=getBonePose.ReturnType.GetMethod("Apply")!;
        var transform=TypeOf("Core.Transform");
        identity=transform.GetProperty("Identity")!;
        translation=transform.GetField("Position")!;
        rotationField=transform.GetField("Rotation");
        slot=Enum.Parse(TypeOf("Game.Posing.PoseInfoSlot"),"Character");
        var components=TypeOf("Core.TransformComponents");
        none=Enum.Parse(components,"None");position=Enum.Parse(components,"Position");
        try{positionRotation=Enum.ToObject(components,Convert.ToInt64(position)|Convert.ToInt64(Enum.Parse(components,"Rotation")));}catch(ArgumentException){positionRotation=null;}
        disabled=TypeOf("Game.Posing.BoneIKInfo").GetField("Disabled")!.GetValue(null)!;
        noMirror=Enum.Parse(TypeOf("Game.Posing.PoseMirrorMode"),"None");
        start=serviceType.GetEvent("SkeletonUpdateStart")!;end=serviceType.GetEvent("SkeletonUpdateEnd")!;
        startHandler=Delegate.CreateDelegate(start.EventHandlerType!,this,nameof(Begin));
        endHandler=Delegate.CreateDelegate(end.EventHandlerType!,this,nameof(Finish));
        end.AddEventHandler(skeletonService,endHandler);
        try{start.AddEventHandler(skeletonService,startHandler);}catch{end.RemoveEventHandler(skeletonService,endHandler);throw;}
    }

    public void Publish(Dictionary<string,Vector3> next){lock(gate){offsets=next;rotations=new();updated=Stopwatch.GetTimestamp();}}
    public void Publish(Dictionary<string,Vector3> next,Dictionary<string,(Quaternion Delta,Quaternion Bone)> turns){lock(gate){offsets=next;rotations=turns;updated=Stopwatch.GetTimestamp();}}
    void Restore(){
        if(capability!=null&&ReferenceEquals(poseInfo.GetValue(capability),shadow))poseInfo.SetValue(capability,original);
        capability=null;original=null;shadow=null;
    }
    void Begin(){
        lock(gate)try{
            Restore();
            long now=Stopwatch.GetTimestamp();
            float dt=lastFrame==0?1f/60:Math.Clamp((float)Stopwatch.GetElapsedTime(lastFrame,now).TotalSeconds,0,.05f);
            lastFrame=now;
            bool valid=validActor();
            if(disposed||Error!=null||offsets.Count==0||!valid&&(!FadeOnInvalid||appliedOffsets.Count==0)){
                appliedOffsets.Clear();appliedRotations.Clear();
                return;
            }
            double age=Stopwatch.GetElapsedTime(updated,now).TotalSeconds;
            float weight=valid?Math.Clamp((float)((.35-age)/.15),0,1):0;
            if(weight==0&&appliedOffsets.Values.All(v=>v.LengthSquared()<1e-8f)&&appliedRotations.Values.All(q=>q.W>.99999f)){appliedOffsets.Clear();appliedRotations.Clear();return;}
            var entity=getEntity.Invoke(manager,[entityId]);
            if(entity==null||!actorObject.DeclaringType!.IsInstanceOfType(entity)||actorObject.GetValue(entity) is not IGameObject actor||
               actor.Address!=key.Address||actor.ObjectIndex!=key.Index||actor.GameObjectId!=key.Id)return;
            var cap=getCapability.Invoke(entity,null)!;
            var previous=poseInfo.GetValue(cap)!;
            var copy=clone.Invoke(previous,null)!;
            foreach(var (name,delta) in offsets){
                if(!boneIds.TryGetValue(name,out var id))boneIds[name]=id=Activator.CreateInstance(boneIdType,name,0,slot)!;
                var bone=getBonePose.Invoke(copy,[id]);
                // Filter in pose time so a repeated solver sample still moves continuously.
                var prior=appliedOffsets.GetValueOrDefault(name);
                var step=(weight*delta-prior)*(1-MathF.Exp(-dt/.035f));
                float distance=step.Length();
                if(distance>2.5f*dt)step*=2.5f*dt/distance;
                var filtered=prior+step;
                appliedOffsets[name]=filtered;
                var value=identity.GetValue(null)!;translation.SetValue(value,filtered);
                bool turn=RotationSupported&&(rotations.ContainsKey(name)||appliedRotations.ContainsKey(name));
                if(turn){
                    var (want,boneRotation)=rotations.GetValueOrDefault(name,(Quaternion.Identity,Quaternion.Identity));
                    var priorTurn=appliedRotations.GetValueOrDefault(name,Quaternion.Identity);
                    var goal=Quaternion.Slerp(Quaternion.Identity,want,weight);
                    var turned=Quaternion.Normalize(Quaternion.Slerp(priorTurn,goal,1-MathF.Exp(-dt/.035f)));
                    appliedRotations[name]=turned;
                    // Model-space delta, or the same turn expressed in the bone's own frame.
                    var applied=LocalRotation?Quaternion.Normalize(Quaternion.Conjugate(boneRotation)*turned*boneRotation):turned;
                    rotationField!.SetValue(value,applied);
                }
                apply.Invoke(bone,[value,null,none,turn?positionRotation!:position,disabled,noMirror,true]);
            }
            capability=cap;original=previous;shadow=copy;
            poseInfo.SetValue(cap,copy);Frames++;
        }catch(Exception ex){Error=ex.GetBaseException().Message;}
    }
    void Finish(){lock(gate)try{Restore();}catch(Exception ex){Error=ex.GetBaseException().Message;}}
    public void Dispose(){
        lock(gate){disposed=true;Restore();}
        start.RemoveEventHandler(skeletonService,startHandler);
        end.RemoveEventHandler(skeletonService,endHandler);
    }
}
