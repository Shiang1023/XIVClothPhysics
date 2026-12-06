using System.Numerics;
namespace XIVClothPhysics;

// Preview-only policy. Motion is a solver frame proxy, not a gait classifier.
// Never changes fixed positions, collision ordering or user-authored settings.
public sealed class GarmentAdaptiveSettings {
    public bool MotionGuide=true,CoordinateMetrics=true;
    public float MinHemGuide=.35f,MotionSpeed=2.5f,Response=.12f,MetricStrength=.75f;
    public void Sanitize(){
        static float S(float x,float lo,float hi,float d)=>float.IsFinite(x)?Math.Clamp(x,lo,hi):d;
        MinHemGuide=S(MinHemGuide,0,1,.35f);MotionSpeed=S(MotionSpeed,.5f,6,2.5f);
        Response=S(Response,.03f,.5f,.12f);MetricStrength=S(MetricStrength,0,1,.75f);
    }
}
public sealed class GarmentAdaptiveState {
    public float Motion {get;private set;}
    public float HemMultiplier {get;private set;}=1;
    public bool Rejected {get;private set;}
    public void Reset(){Motion=0;HemMultiplier=1;Rejected=false;}
    public void Update(Vector3 velocity,bool jump,float dt,GarmentAdaptiveSettings? settings){
        if(settings==null||!settings.MotionGuide){Reset();return;}
        settings.Sanitize();
        Rejected=jump||!float.IsFinite(velocity.LengthSquared())||velocity.Length()>12;
        if(!Rejected){
            float t=Math.Clamp(velocity.Length()/settings.MotionSpeed,0,1);
            float goal=t*t*(3-2*t);
            Motion+=(goal-Motion)*(1-MathF.Exp(-dt/settings.Response));
        }
        HemMultiplier=1-(1-settings.MinHemGuide)*Motion;
    }
    public float Influence(float distance){
        float t=Math.Clamp(distance,0,1);t=t*t*(3-2*t);
        return 1+(HemMultiplier-1)*t;
    }
}
// Works on constraint targets only; no vertex projection. Fully movable faces
// are eligible, so constraints connected to hard pins are not modified here.
public sealed class GarmentMetricCoordinator {
    public readonly record struct Face(int A,int B,int C,float BindArea);
    public readonly record struct Evidence(int Eligible,int ConflictsBefore,int ConflictsAfter,int ChangedEdges);
    readonly Face[] faces;
    readonly float[] rest,original;
    public Evidence Last {get;private set;}
    public GarmentMetricCoordinator(float[] rest,Face[] faces){
        this.rest=(float[])rest.Clone();this.faces=faces;original=new float[rest.Length];
    }
    public void Clear()=>Last=default;
    public static float Area(float a,float b,float c){
        // Stable Heron form; impossible or degenerate edge triples are zero.
        if(a<b)(a,b)=(b,a);if(b<c)(b,c)=(c,b);if(a<b)(a,b)=(b,a);
        if(c<=0||a>=b+c)return 0;
        return .25f*MathF.Sqrt(Math.Max(0,(a+(b+c))*(c-(a-b))*(c+(a-b))*(a+(b-c))));
    }
    bool Conflict(Face f,float[] lengths,float min,float max){
        float ratio=Area(lengths[f.A],lengths[f.B],lengths[f.C])/f.BindArea;
        return !float.IsFinite(ratio)||ratio<min-.001f||ratio>max+.001f;
    }
    public void Apply(float[] lengths,float min,float max,float strength){
        Array.Copy(lengths,original,lengths.Length);
        int before=0,after=0,changed=0;
        foreach(var f in faces)if(Conflict(f,lengths,min,max))before++;
        // Two bounded sweeps, each moving the local target triple toward its
        // bind lengths only. Shared edges may affect adjacent faces; report
        // remaining conflicts rather than assert global compatibility.
        if(strength>0)for(int pass=0;pass<2;pass++)foreach(var f in faces){
            if(!Conflict(f,lengths,min,max))continue;
            float t=.5f;
            for(int k=0;k<4;k++){
                float a=lengths[f.A]+(rest[f.A]-lengths[f.A])*t;
                float b=lengths[f.B]+(rest[f.B]-lengths[f.B])*t;
                float c=lengths[f.C]+(rest[f.C]-lengths[f.C])*t;
                float ratio=Area(a,b,c)/f.BindArea;
                if(ratio>=min&&ratio<=max)break;
                t=(1+t)*.5f;
            }
            t*=strength;
            lengths[f.A]+=(rest[f.A]-lengths[f.A])*t;
            lengths[f.B]+=(rest[f.B]-lengths[f.B])*t;
            lengths[f.C]+=(rest[f.C]-lengths[f.C])*t;
        }
        foreach(var f in faces)if(Conflict(f,lengths,min,max))after++;
        for(int i=0;i<lengths.Length;i++)if(MathF.Abs(lengths[i]-original[i])>1e-6f)changed++;
        Last=new(faces.Length,before,after,changed);
    }
}
