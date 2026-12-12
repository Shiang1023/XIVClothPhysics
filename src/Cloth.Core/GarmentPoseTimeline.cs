using System.Numerics;
namespace XIVClothPhysics;

// Timestamped CPU preview poses. Each snapshot owns its arrays. No native
// access, extrapolation or claim of per-bone transform interpolation.
public sealed class GarmentPoseTimeline {
    public readonly record struct SceneFrame(Vector3 Position,Quaternion Rotation,Vector3 Scale){
        public bool Valid=>float.IsFinite(Position.LengthSquared())&&float.IsFinite(Scale.LengthSquared())&&
            Scale.X>0&&Scale.Y>0&&Scale.Z>0&&MathF.Abs(Rotation.LengthSquared()-1)<.01f;
        public Matrix4x4 ModelToWorld=>Matrix4x4.CreateScale(Scale)*Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(Rotation))*Matrix4x4.CreateTranslation(Position);
        public static SceneFrame? Blend(SceneFrame? first,SceneFrame? second,float t)=>
            first is {} a&&second is {} b?new SceneFrame(Vector3.Lerp(a.Position,b.Position,t),
                Quaternion.Slerp(a.Rotation,b.Rotation,t),Vector3.Lerp(a.Scale,b.Scale,t)):null;
    }
    public sealed record Pose(double Time,Vector3 Origin,Quaternion Rotation,Quaternion Pelvis,
        BodyCapsule[] Capsules,Vector3[] Nodes,Vector3[] Render,Vector3 PelvisTranslation=default,SceneFrame? Scene=null,Vector3[]? Body=null,bool[]? BodyValid=null);
    readonly List<Pose> samples=new();
    public int Count=>samples.Count;
    public double LatestTime=>samples.Count==0?double.NaN:samples[^1].Time;
    public int HeldOldest {get;private set;}
    public int HeldNewest {get;private set;}
    public int Interpolated {get;private set;}
    public void Clear(){samples.Clear();HeldOldest=HeldNewest=Interpolated=0;transitionFrom=null;}
    // 0.5.70: a pose applied at once (Brio) gives the cloth no motion to react
    // to; the solver would start from the bone-driven shape, which may already
    // have the legs through the skirt. Instead the body is blended from the
    // last pose into the new one over a short time, so the legs push the cloth.
    Pose? transitionFrom;double transitionStart,transitionLength;
    public bool InTransition=>transitionFrom!=null;
    public Pose? Latest=>samples.Count==0?null:samples[^1];
    // Largest move of any garment or body point between the latest sample and a candidate.
    public float JumpTo(Vector3[] render,Vector3[]? body){
        if(samples.Count==0)return 0;var last=samples[^1];float worst=0;
        if(last.Render.Length==render.Length)for(int i=0;i<render.Length;i++)worst=Math.Max(worst,Vector3.DistanceSquared(last.Render[i],render[i]));
        if(body!=null&&last.Body!=null&&last.Body.Length==body.Length)for(int i=0;i<body.Length;i+=3)worst=Math.Max(worst,Vector3.DistanceSquared(last.Body[i],body[i]));
        return MathF.Sqrt(worst);
    }
    public void BeginTransition(double length){
        if(samples.Count==0||!(length>0))return;
        transitionFrom=samples[^1];transitionStart=transitionFrom.Time;transitionLength=length;
    }
    public Pose EvaluateSmooth(double time){
        var pose=Evaluate(time);
        if(transitionFrom is not {} from)return pose;
        double u=(time-transitionStart)/transitionLength;
        if(u>=1){transitionFrom=null;return pose;}
        if(u<=0)return pose;
        if(from.Capsules.Length!=pose.Capsules.Length||from.Nodes.Length!=pose.Nodes.Length||from.Render.Length!=pose.Render.Length){transitionFrom=null;return pose;}
        float w=(float)Math.Clamp(u,0,1);w=w*w*(3-2*w);
        return Mix(from,pose,w,time);
    }
    public void Add(Pose pose){
        if(!double.IsFinite(pose.Time))throw new ArgumentException("Invalid pose timestamp");
        if(samples.Count>0){
            var last=samples[^1];
            if(pose.Time<last.Time||pose.Time-last.Time>.25||
                last.Capsules.Length!=pose.Capsules.Length||last.Nodes.Length!=pose.Nodes.Length||last.Render.Length!=pose.Render.Length||
                (last.Body?.Length??-1)!=(pose.Body?.Length??-1))Clear();
            else if(pose.Time==last.Time)samples.RemoveAt(samples.Count-1);
        }
        samples.Add(pose with{Capsules=(BodyCapsule[])pose.Capsules.Clone(),Nodes=(Vector3[])pose.Nodes.Clone(),Render=(Vector3[])pose.Render.Clone(),
            Body=(Vector3[]?)pose.Body?.Clone(),BodyValid=(bool[]?)pose.BodyValid?.Clone()});
        while(samples.Count>64)samples.RemoveAt(0);
    }
    public Pose Evaluate(double time){
        if(samples.Count==0||!double.IsFinite(time))throw new InvalidOperationException("No valid pose timeline");
        if(time<=samples[0].Time){HeldOldest++;return samples[0];}
        if(time>=samples[^1].Time){HeldNewest++;return samples[^1];}
        int i=samples.Count-2;while(i>0&&samples[i].Time>time)i--;
        var a=samples[i];var b=samples[i+1];float t=(float)((time-a.Time)/(b.Time-a.Time));
        Interpolated++;
        return Mix(a,b,t,time);
    }
    // 0.5.70: one pose between two others (capsules turn instead of shortening).
    public static Pose Mix(Pose a,Pose b,float t,double time){
        var caps=new BodyCapsule[a.Capsules.Length];
        for(int k=0;k<caps.Length;k++){
            var x=a.Capsules[k];var y=b.Capsules[k];
            // Interpolate the capsule midpoint and segment orientation/length.
            // Avoid shortening a rapidly rotating limb through endpoint lerp.
            var dx=x.B-x.A;var dy=y.B-y.A;float lx=dx.Length(),ly=dy.Length();
            var center=Vector3.Lerp((x.A+x.B)*.5f,(y.A+y.B)*.5f,t);
            Vector3 axis;
            if(lx>1e-6f&&ly>1e-6f){
                var u=dx/lx;var v=dy/ly;float dot=Math.Clamp(Vector3.Dot(u,v),-1,1);
                Quaternion turn;
                if(dot<-.9999f){
                    var n=Vector3.Normalize(Vector3.Cross(u,MathF.Abs(u.X)<.7f?Vector3.UnitX:Vector3.UnitY));
                    turn=Quaternion.CreateFromAxisAngle(n,MathF.PI);
                }else turn=Quaternion.Normalize(new Quaternion(Vector3.Cross(u,v),1+dot));
                axis=Vector3.Transform(u,Quaternion.Slerp(Quaternion.Identity,turn,t))*(lx+(ly-lx)*t)*.5f;
            }else axis=Vector3.Lerp(dx,dy,t)*.5f;
            caps[k]=new(center-axis,center+axis,x.Radius+(y.Radius-x.Radius)*t);
        }
        static Vector3[] Blend(Vector3[] a,Vector3[] b,float t){
            var result=new Vector3[a.Length];for(int k=0;k<a.Length;k++)result[k]=Vector3.Lerp(a[k],b[k],t);return result;
        }
        return new(time,Vector3.Lerp(a.Origin,b.Origin,t),Quaternion.Slerp(a.Rotation,b.Rotation,t),
            Quaternion.Slerp(a.Pelvis,b.Pelvis,t),caps,Blend(a.Nodes,b.Nodes,t),Blend(a.Render,b.Render,t),
            Vector3.Lerp(a.PelvisTranslation,b.PelvisTranslation,t),SceneFrame.Blend(a.Scene,b.Scene,t),
            a.Body!=null&&b.Body!=null&&a.Body.Length==b.Body.Length?Blend(a.Body,b.Body,t):b.Body,
            a.BodyValid!=null&&b.BodyValid!=null&&a.BodyValid.Length==b.BodyValid.Length?a.BodyValid.Zip(b.BodyValid,(x,y)=>x&&y).ToArray():b.BodyValid);
    }
}
