using System.Numerics;
namespace XIVClothPhysics;

// Signed hinge angle about the shared edge, independent of input face winding.
// XPBD with analytical gradients. No global inversion or self-contact guarantee.
public sealed class GarmentHinge(int a,int b,int c,int d,float restAngle) {
    public readonly int A=a,B=b,C=c,D=d;
    public readonly float RestAngle=restAngle;
    public float Target=restAngle,Lambda;
    public static float Wrap(float value)=>MathF.Atan2(MathF.Sin(value),MathF.Cos(value));
    public static bool Evaluate(Vector3 a,Vector3 b,Vector3 c,Vector3 d,out float angle,out Vector3 ga,out Vector3 gb,out Vector3 gc,out Vector3 gd){
        angle=0;ga=gb=gc=gd=Vector3.Zero;
        var e=b-a;float l2=e.LengthSquared();
        if(!float.IsFinite(l2)||l2<1e-12f)return false;
        float l=MathF.Sqrt(l2);var n=Vector3.Cross(e,c-a);var m=Vector3.Cross(d-a,e);
        float n2=n.LengthSquared(),m2=m.LengthSquared();
        // Refuse tiny altitudes and invalid normals rather than amplify them.
        if(!float.IsFinite(n2)||!float.IsFinite(m2)||n2<l2*1e-10f||m2<l2*1e-10f)return false;
        var u=n/MathF.Sqrt(n2);var v=m/MathF.Sqrt(m2);
        angle=MathF.Atan2(Vector3.Dot(e/l,Vector3.Cross(u,v)),Math.Clamp(Vector3.Dot(u,v),-1,1));
        gc=-l*n/n2;gd=-l*m/m2;
        gb=-Vector3.Dot(c-a,e)/l2*gc-Vector3.Dot(d-a,e)/l2*gd;ga=-gb-gc-gd;
        return float.IsFinite(ga.LengthSquared()+gb.LengthSquared()+gc.LengthSquared()+gd.LengthSquared()+angle);
    }
    public bool Measure(Vector3[] p,out float angle)=>Evaluate(p[A],p[B],p[C],p[D],out angle,out _,out _,out _,out _);
    public bool Solve(Vector3[] p,float[] w,float alpha,float maxShift){
        if(!Evaluate(p[A],p[B],p[C],p[D],out float angle,out var ga,out var gb,out var gc,out var gd))return false;
        float wa=w[A],wb=w[B],wc=w[C],wd=w[D];
        float denominator=wa*ga.LengthSquared()+wb*gb.LengthSquared()+wc*gc.LengthSquared()+wd*gd.LengthSquared()+alpha;
        if(!float.IsFinite(denominator)||denominator<1e-8f)return false;
        float dl=(-Wrap(angle-Target)-alpha*Lambda)/denominator;
        float peak=Math.Max(Math.Max(wa*ga.Length(),wb*gb.Length()),Math.Max(wc*gc.Length(),wd*gd.Length()))*MathF.Abs(dl);
        if(!float.IsFinite(peak))return false;
        if(peak>maxShift)dl*=maxShift/peak;
        Lambda+=dl;
        p[A]+=wa*dl*ga;p[B]+=wb*dl*gb;p[C]+=wc*dl*gc;p[D]+=wd*dl*gd;
        return true;
    }
}
