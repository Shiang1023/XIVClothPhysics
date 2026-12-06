using System.Numerics;
namespace XIVClothPhysics;

// A bounded, local side-history heuristic, not continuous collision detection.
// Capsule indices must denote the same anatomical segments throughout a run.
public sealed class GarmentSideContacts {
    struct History { public Vector3 Normal; public float Age; public bool Active; }
    History[] history=[];
    float[] budget=[];
    bool[] touched=[];
    BodyCapsule[] previous=[];
    int count;
    float dt,limit,gap;
    const float Band=.045f,Timeout=.35f;
    public int Detected {get;private set;}
    public int Corrected {get;private set;}
    public int Pending {get;private set;}
    public int HistoryResets {get;private set;}
    public float MaxPairShift {get;private set;}
    public void Clear(){
        Array.Clear(history);previous=[];count=0;
        Detected=Corrected=Pending=HistoryResets=0;MaxPairShift=0;
    }
    static Vector3 Center(Vector3 point,BodyCapsule cap){
        var axis=cap.B-cap.A;float len=axis.LengthSquared();
        return cap.A+(len>1e-10f?Math.Clamp(Vector3.Dot(point-cap.A,axis)/len,0,1):0)*axis;
    }
    static bool TryTransport(BodyCapsule a,BodyCapsule b,out Quaternion q){
        q=Quaternion.Identity;
        if(Vector3.Distance(a.A,b.A)>.18f||Vector3.Distance(a.B,b.B)>.18f||MathF.Abs(a.Radius-b.Radius)>.005f)return false;
        var u=a.B-a.A;var v=b.B-b.A;
        float ul=u.Length(),vl=v.Length();
        if(ul<1e-5f||vl<1e-5f)return ul<1e-5f&&vl<1e-5f;
        if(MathF.Abs(ul-vl)>.04f)return false;
        u/=ul;v/=vl;float dot=Math.Clamp(Vector3.Dot(u,v),-1,1);
        if(dot<.5f)return false;
        q=Quaternion.Normalize(new Quaternion(Vector3.Cross(u,v),1+dot));return true;
    }
    public void Begin(Vector3[] points,float[] weights,IReadOnlyList<BodyCapsule> caps,float dt,float gap,float limit){
        if(caps.Count<1||caps.Count>12||points.Length!=weights.Length||!float.IsFinite(limit)||limit<.002f||limit>.05f)throw new ArgumentException("Invalid side contact settings");
        this.dt=dt;this.gap=gap;this.limit=limit;
        Detected=Corrected=Pending=HistoryResets=0;MaxPairShift=0;
        int size=points.Length*caps.Count;
        if(count!=caps.Count||history.Length!=size){history=new History[size];budget=new float[size];touched=new bool[size];previous=[];count=caps.Count;}
        Array.Fill(budget,limit);Array.Clear(touched);
        for(int j=0;j<count;j++){
            Quaternion rotation=Quaternion.Identity;
            bool valid=previous.Length==count&&TryTransport(previous[j],caps[j],out rotation);
            if(previous.Length==count&&!valid)HistoryResets++;
            for(int i=0;i<points.Length;i++){
                int k=i*count+j;ref var h=ref history[k];
                if(weights[i]<=0||!valid){h=default;}
                else if(h.Normal.LengthSquared()>.5f){
                    h.Normal=Vector3.Transform(h.Normal,rotation);
                    if(h.Active){h.Age+=dt;if(h.Age>Timeout)h=default;}
                }
                // First valid step or a discontinuity can establish history only
                // from a currently clear near-surface point, never a buried one.
                if(weights[i]>0&&h.Normal.LengthSquared()<.5f){
                    var r=points[i]-Center(points[i],caps[j]);float len=r.Length(),radius=caps[j].Radius+gap;
                    if(len>=radius-.00001f&&len<=radius+Band&&len>1e-6f)h.Normal=r/len;
                }
            }
        }
        previous=caps.ToArray();
    }
    static Vector3 Turn(Vector3 from,Vector3 to,float angle,BodyCapsule cap){
        float dot=Math.Clamp(Vector3.Dot(from,to),-1,1);
        float full=MathF.Acos(dot);if(full<=angle)return to;
        var tangent=to-from*dot;
        if(tangent.LengthSquared()<1e-10f){
            var axis=cap.B-cap.A;
            tangent=Vector3.Cross(axis,from);
            if(tangent.LengthSquared()<1e-10f)tangent=Vector3.Cross(from,MathF.Abs(from.X)<.7f?Vector3.UnitX:Vector3.UnitY);
        }
        return Vector3.Normalize(from*MathF.Cos(angle)+Vector3.Normalize(tangent)*MathF.Sin(angle));
    }
    public Vector3 Project(int i,int j,Vector3 point,BodyCapsule cap,out bool hit){
        int k=i*count+j;ref var h=ref history[k];
        var center=Center(point,cap);var radial=point-center;float len=radial.Length(),radius=cap.Radius+gap;
        var n=len>1e-6f?radial/len:h.Normal;
        if(h.Normal.LengthSquared()>.5f){
            float dot=Vector3.Dot(n,h.Normal);
            // Only near-surface reversals. No global classification of cloth side.
            if(!h.Active&&len<=radius+Band&&dot<-.25f){h.Active=true;h.Age=0;Detected++;}
            if(h.Active&&(len>radius+Band||dot>=.5f)){h.Active=false;h.Age=0;h.Normal=default;}
        }
        if(!h.Active)return cap.Project(point,gap,out hit);
        // Rotate around the proxy instead of pulling a clear point through it.
        // Budget is shared across all solver iterations for this node/capsule pair.
        float left=budget[k];hit=false;if(left<=1e-7f)return point;
        if(n.LengthSquared()<.5f)return point;
        float turnBudget=left*.65f;
        float angle=Math.Min(.5f,turnBudget/Math.Max(len,.005f));
        var turned=Turn(n,h.Normal,angle,cap);
        float newLen=len+Math.Min(Math.Max(0,radius-len),left*.35f);
        var candidate=center+turned*newLen;
        candidate=point+GarmentStability.Limit(candidate-point,left);
        float before=GarmentContacts.Penetration(point,cap,gap),after=GarmentContacts.Penetration(candidate,cap,gap);
        // In particular never make a clear point penetrate in order to repair it.
        if(after>before+1e-6f)return point;
        float shift=Vector3.Distance(point,candidate);
        if(shift<=1e-7f)return point;
        budget[k]=Math.Max(0,left-shift);MaxPairShift=Math.Max(MaxPairShift,limit-budget[k]);
        if(!touched[k]){touched[k]=true;Corrected++;}
        hit=true;return candidate;
    }
    public void End(Vector3[] points,float[] weights,IReadOnlyList<BodyCapsule> caps){
        for(int i=0;i<points.Length;i++)for(int j=0;j<count;j++){
            int k=i*count+j;ref var h=ref history[k];
            if(weights[i]<=0){h=default;continue;}
            var radial=points[i]-Center(points[i],caps[j]);float len=radial.Length(),radius=caps[j].Radius+gap;
            if(len>radius+Band){h=default;continue;}
            if(h.Active){
                if(len>1e-6f&&Vector3.Dot(radial/len,h.Normal)>=.5f){h=default;}
                else{Pending++;continue;}
            }
            if(len>=radius-.00001f&&len>1e-6f){h.Normal=radial/len;h.Age=0;}
            else h=default;
        }
    }
}
