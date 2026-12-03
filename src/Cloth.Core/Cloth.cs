using System.Numerics;
namespace XIVClothPhysics;

public sealed class ClothSettings {
    public float Gravity=9.8f, Stretch=.75f, Bend=.45f, Gap=.003f, Damping=2.4f, Inertia=1f;
    public int Iterations=7;
    public bool Body=true, Self=true;
    public void Sanitize() {
        static float Safe(float x,float lo,float hi,float fallback)=>float.IsFinite(x)?Math.Clamp(x,lo,hi):fallback;
        Gravity=Safe(Gravity,0,20,9.8f); Stretch=Safe(Stretch,0,1,.75f); Bend=Safe(Bend,0,1,.45f);
        Gap=Safe(Gap,.001f,.008f,.003f); Damping=Safe(Damping,0,12,2.4f); Inertia=Safe(Inertia,0,1,1);
        Iterations=Math.Clamp(Iterations,3,15);
    }
}
public sealed class Cloth {
    public readonly Vector3[] Rest, P, V, Prev;
    public readonly float[] W;
    public readonly List<Constraint> Edges=new(), Bends=new();
    readonly List<(int,int)> pairs=new();
    public int Contacts, SelfContacts;
    public sealed class Constraint(int a,int b,float length) {public int A=a,B=b; public float L=length,Lambda;}
    // Original procedural two-panel demonstration; no extracted game or mod assets.
    public Cloth() {
        const int cols=7, rows=12, count=cols*rows;
        Rest=new Vector3[count*2]; W=new float[Rest.Length]; P=new Vector3[Rest.Length]; V=new Vector3[Rest.Length]; Prev=new Vector3[Rest.Length];
        var adj=new HashSet<(int,int)>();
        void Add(List<Constraint> list,int a,int b) {
            var k=(Math.Min(a,b),Math.Max(a,b)); if(!adj.Add(k))return;
            list.Add(new(k.Item1,k.Item2,Vector3.Distance(Rest[a],Rest[b])));
        }
        for(int side=0;side<2;side++)for(int r=0;r<rows;r++)for(int c=0;c<cols;c++){
            int i=side*count+r*cols+c;float u=(float)c/(cols-1),v=(float)r/(rows-1),sign=side==0?-1:1;
            Rest[i]=new(sign*(.055f+.112f*u+.015f*v),.15f-.35f*v,.103f+.03f*MathF.Sin(MathF.PI*u)+.015f*v);
            W[i]=r==0?0:1;
        }
        for(int side=0;side<2;side++)for(int r=0;r<rows;r++)for(int c=0;c<cols;c++){
            int i=side*count+r*cols+c;
            if(c+1<cols)Add(Edges,i,i+1); if(r+1<rows)Add(Edges,i,i+cols);
            if(r+1<rows&&c+1<cols){Add(Edges,i,i+cols+1);Add(Edges,i+1,i+cols);}
            if(c+2<cols)Add(Bends,i,i+2); if(r+2<rows)Add(Bends,i,i+2*cols);
        }
        for(int i=0;i<Rest.Length;i++)for(int j=i+1;j<Rest.Length;j++)
            if(W[i]+W[j]>0&&!adj.Contains((i,j))&&Vector3.Distance(Rest[i],Rest[j])>.006f)pairs.Add((i,j));
        Reset(Vector3.Zero,Quaternion.Identity);
    }
    public static Vector3 World(Vector3 p,Vector3 o,Quaternion q)=>Vector3.Transform(p,q)+o;
    public static Vector3 Local(Vector3 p,Vector3 o,Quaternion q)=>Vector3.Transform(p-o,Quaternion.Conjugate(q));
    public void Reset(Vector3 o,Quaternion q){for(int i=0;i<P.Length;i++){P[i]=Prev[i]=World(Rest[i],o,q);V[i]=Vector3.Zero;}Contacts=SelfContacts=0;}
    public void Carry(Vector3 d){for(int i=0;i<P.Length;i++){P[i]+=d;Prev[i]+=d;}}
    void Solve(Constraint c,float alpha){float wa=W[c.A],wb=W[c.B];if(wa+wb==0)return;Vector3 delta=P[c.A]-P[c.B];float d=delta.Length();if(d<1e-9f)return;float dl=(-(d-c.L)-alpha*c.Lambda)/(wa+wb+alpha);c.Lambda+=dl;var n=delta*(dl/d);P[c.A]+=wa*n;P[c.B]-=wb*n;}
    // Simplified elliptical torso proxy in local coordinates, not a full body mesh.
    static Vector3 Contact(Vector3 v,float gap,out bool hit){
        hit=false;if(v.Y<-.21f||v.Y>.16f)return v;
        float rx=.115f+gap,rz=.095f+gap;
        float r=MathF.Sqrt(v.X*v.X/(rx*rx)+v.Z*v.Z/(rz*rz));
        if(r>=1)return v;hit=true;if(r<1e-8f)return new(rx,v.Y,0);return new(v.X/r,v.Y,v.Z/r);
    }
    public void Step(float dt,ClothSettings s,Vector3 o,Quaternion q,IReadOnlyList<BodyCapsule>? bodyCapsules=null){
        if(!float.IsFinite(dt)||dt<=0||dt>.05f)throw new ArgumentOutOfRangeException(nameof(dt));
        s.Sanitize(); Contacts=SelfContacts=0;
        float aS=(1-s.Stretch)*.00000025f/(dt*dt),aB=(1-s.Bend)*.00002f/(dt*dt),damp=MathF.Exp(-s.Damping*dt);
        for(int i=0;i<P.Length;i++){Prev[i]=P[i];if(W[i]==0){P[i]=World(Rest[i],o,q);continue;}V[i]*=damp;P[i]+=V[i]*dt;P[i].Y-=s.Gravity*dt*dt;}
        foreach(var c in Edges)c.Lambda=0;foreach(var c in Bends)c.Lambda=0;
        for(int it=0;it<s.Iterations;it++){
            foreach(var c in Edges)Solve(c,aS);foreach(var c in Bends)Solve(c,aB);
            if(s.Self)foreach(var (i,j) in pairs){var v=P[i]-P[j];float d2=v.LengthSquared();if(d2>=.004f*.004f||d2<1e-14f)continue;float d=MathF.Sqrt(d2),wa=W[i],wb=W[j];var delta=v*((.004f-d)/(d*(wa+wb)));P[i]+=wa*delta;P[j]-=wb*delta;SelfContacts++;}
            if(s.Body)for(int i=0;i<P.Length;i++)if(W[i]>0){
                if(bodyCapsules==null){var v=Contact(Local(P[i],o,q),s.Gap,out bool hit);if(hit){P[i]=World(v,o,q);Contacts++;}}
                else foreach(var capsule in bodyCapsules){P[i]=capsule.Project(P[i],s.Gap,out bool hit);if(hit)Contacts++;}
            }
        }
        for(int i=0;i<P.Length;i++){V[i]=(P[i]-Prev[i])/dt;float speed=V[i].Length();if(speed>3)V[i]*=3/speed;}
    }
    public bool IsFinite()=>P.All(p=>float.IsFinite(p.X)&&float.IsFinite(p.Y)&&float.IsFinite(p.Z));
}
