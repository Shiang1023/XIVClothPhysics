using System.Numerics;
namespace XIVClothPhysics;

// Linear swept point vs linearly moving capsule endpoints/radius.
// Conservative advancement with a relative Lipschitz speed bound.
// Bounded iterations; unresolved paths are explicitly reported, not certified clear.
public sealed class GarmentCcd {
    public enum Result { Clear, Hit, InitiallyInside, Unresolved }
    public readonly record struct Hit(float Time,Vector3 Normal,float Plane);
    const float Tolerance=.00005f;
    static Vector3 Center(Vector3 p,Vector3 a,Vector3 b){
        var axis=b-a;float l=axis.LengthSquared();
        return a+(l>1e-10f?Math.Clamp(Vector3.Dot(p-a,axis)/l,0,1):0)*axis;
    }
    public static bool Compatible(BodyCapsule a,BodyCapsule b){
        if(Vector3.Distance(a.A,b.A)>.18f||Vector3.Distance(a.B,b.B)>.18f||MathF.Abs(a.Radius-b.Radius)>.005f)return false;
        var u=a.B-a.A;var v=b.B-b.A;float ul=u.Length(),vl=v.Length();
        if(ul<1e-5f||vl<1e-5f)return ul<1e-5f&&vl<1e-5f;
        return MathF.Abs(ul-vl)<=.04f&&Vector3.Dot(u/ul,v/vl)>=.5f;
    }
    public static Result Sweep(Vector3 start,Vector3 end,BodyCapsule from,BodyCapsule to,float gap,out Hit hit){
        hit=default;
        float r=Math.Max(from.Radius,to.Radius)+gap+Tolerance;
        var extent=new Vector3(r);
        var lo=Vector3.Min(Vector3.Min(from.A,from.B),Vector3.Min(to.A,to.B))-extent;
        var hi=Vector3.Max(Vector3.Max(from.A,from.B),Vector3.Max(to.A,to.B))+extent;
        var pl=Vector3.Min(start,end);var ph=Vector3.Max(start,end);
        if(ph.X<lo.X||pl.X>hi.X||ph.Y<lo.Y||pl.Y>hi.Y||ph.Z<lo.Z||pl.Z>hi.Z)return Result.Clear;
        var dp=end-start;var da=to.A-from.A;var db=to.B-from.B;
        float bound=Math.Max((dp-da).Length(),(dp-db).Length())+MathF.Abs(to.Radius-from.Radius);
        float t=0;
        for(int k=0;k<48;k++){
            var point=Vector3.Lerp(start,end,t);var a=Vector3.Lerp(from.A,to.A,t);var b=Vector3.Lerp(from.B,to.B,t);
            float radius=from.Radius+(to.Radius-from.Radius)*t+gap;
            var radial=point-Center(point,a,b);float length=radial.Length(),distance=length-radius;
            if(!float.IsFinite(distance)||!float.IsFinite(bound))return Result.Unresolved;
            if(k==0&&distance<-Tolerance)return Result.InitiallyInside;
            if(distance<=Tolerance){
                if(length<1e-7f)return Result.Unresolved;
                var n=radial/length;
                var u=b-a;var v=to.B-to.A;
                if(u.LengthSquared()>1e-10f&&v.LengthSquared()>1e-10f){
                    u=Vector3.Normalize(u);v=Vector3.Normalize(v);float dot=Vector3.Dot(u,v);
                    if(dot<-.9f)return Result.Unresolved;
                    n=Vector3.Transform(n,Quaternion.Normalize(new Quaternion(Vector3.Cross(u,v),1+dot)));
                }
                // A supporting plane of the end capsule, on the impact side.
                // Retain tangential motion; this is conservative and may overconstrain.
                float plane=Math.Max(Vector3.Dot(to.A,n),Vector3.Dot(to.B,n))+to.Radius+gap;
                hit=new(t,n,plane);return Result.Hit;
            }
            if(bound<1e-8f||distance>bound*(1-t)+Tolerance)return Result.Clear;
            float next=Math.Min(1,t+(distance-Tolerance*.5f)/bound*.9f);
            if(next<=t)return Result.Unresolved;
            t=next;
        }
        return Result.Unresolved;
    }
    readonly Vector3[] start;
    readonly Hit[] hits;
    readonly bool[] active;
    readonly float[] remaining;
    BodyCapsule[] previous=[];
    bool historyValid;
    float previousGap;
    public int Hits {get;private set;}
    public int Corrected {get;private set;}
    public int Unresolved {get;private set;}
    public int InitiallyInside {get;private set;}
    public int HistoryResets {get;private set;}
    public int Residual {get;private set;}
    public float MaxResidual {get;private set;}
    public float MaxCorrection {get;private set;}
    public long TotalHits {get;private set;}
    public long TotalCorrected {get;private set;}
    public long TotalUnresolved {get;private set;}
    public GarmentCcd(int count){start=new Vector3[count];hits=new Hit[count];active=new bool[count];remaining=new float[count];}
    void ClearStep(){
        Array.Clear(active);Hits=Corrected=Unresolved=InitiallyInside=HistoryResets=Residual=0;
        MaxResidual=MaxCorrection=0;
    }
    public void Clear(){ClearStep();previous=[];historyValid=false;TotalHits=TotalCorrected=TotalUnresolved=0;}
    public void Begin(Vector3[] p,IReadOnlyList<BodyCapsule> caps,float gap,bool discontinuity){
        ClearStep();Array.Copy(p,start,p.Length);Array.Fill(remaining,.12f);
        historyValid=!discontinuity&&previous.Length==caps.Count&&MathF.Abs(previousGap-gap)<1e-6f;
        if(!historyValid&&previous.Length>0)HistoryResets++;
        previousGap=gap;
    }
    public void Detect(Vector3[] p,float[] w,IReadOnlyList<BodyCapsule> caps,float gap){
        if(historyValid){
            // Capsule indices must be stable anatomical identities; skip jumps.
            for(int j=0;j<caps.Count;j++){
                if(!Compatible(previous[j],caps[j])){HistoryResets++;continue;}
                for(int i=0;i<p.Length;i++){
                    if(w[i]<=0)continue;
                    if(Vector3.DistanceSquared(start[i],p[i])>.25f*.25f){Unresolved++;continue;}
                    var result=Sweep(start[i],p[i],previous[j],caps[j],gap,out var hit);
                    if(result==Result.InitiallyInside){InitiallyInside++;continue;}
                    if(result==Result.Unresolved){Unresolved++;continue;}
                    if(result!=Result.Hit)continue;
                    if(!active[i]||hit.Time<hits[i].Time){active[i]=true;hits[i]=hit;}
                }
            }
            for(int i=0;i<active.Length;i++)if(active[i])Hits++;
        }
        previous=caps.ToArray();TotalHits+=Hits;TotalUnresolved+=Unresolved;
    }
    public void Project(Vector3[] p,Vector3[] normals){
        for(int i=0;i<p.Length;i++)if(active[i]){
            var h=hits[i];float depth=h.Plane-Vector3.Dot(p[i],h.Normal);
            if(depth<=1e-6f||remaining[i]<=0)continue;
            float shift=Math.Min(depth,remaining[i]);
            if(remaining[i]==.12f){Corrected++;TotalCorrected++;}
            var correction=h.Normal*shift;p[i]+=correction;normals[i]+=correction;
            remaining[i]=Math.Max(0,remaining[i]-shift);MaxCorrection=Math.Max(MaxCorrection,.12f-remaining[i]);
        }
    }
    public void Inspect(Vector3[] p){
        Residual=0;MaxResidual=0;
        for(int i=0;i<p.Length;i++)if(active[i]){
            float depth=hits[i].Plane-Vector3.Dot(p[i],hits[i].Normal);
            if(depth>1e-5f){Residual++;MaxResidual=Math.Max(MaxResidual,depth);}
        }
    }
}
