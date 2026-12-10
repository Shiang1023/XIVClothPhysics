using System.Numerics;
namespace XIVClothPhysics;

// CPU-only preview collision, no game memory access.
public readonly record struct BodyCapsule(Vector3 A,Vector3 B,float Radius) {
    public Vector3 Project(Vector3 p,float gap,out bool hit){
        var axis=B-A;float l2=axis.LengthSquared();
        var center=A+(l2>1e-10f?Math.Clamp(Vector3.Dot(p-A,axis)/l2,0,1):0)*axis;
        var delta=p-center;float d2=delta.LengthSquared(),r=Radius+gap;
        hit=d2<r*r;
        if(!hit)return p;
        if(d2>1e-12f)return center+delta*(r/MathF.Sqrt(d2));
        // Exactly on the axis: choose a deterministic perpendicular.
        var n=l2>1e-10f?Vector3.Cross(axis,Math.Abs(axis.X)<.7f*MathF.Sqrt(l2)?Vector3.UnitX:Vector3.UnitY):Vector3.UnitZ;
        return center+Vector3.Normalize(n)*r;
    }
}
public static class CapsuleFit {
    // 0.5.51: largest radius that keeps the given points (the garment's own
    // skinned waist) outside the capsule by gap; a low percentile ignores strays.
    public static float OutsideRadius(BodyCapsule c,IEnumerable<Vector3> points,float gap,float percentile=.05f){
        var axis=c.B-c.A;float l2=axis.LengthSquared();var d=new List<float>();
        foreach(var p in points){
            if(!float.IsFinite(p.LengthSquared()))continue;
            float t=l2>1e-10f?Math.Clamp(Vector3.Dot(p-c.A,axis)/l2,0,1):0;
            d.Add(Vector3.Distance(p,c.A+t*axis));
        }
        if(d.Count<8)return float.NaN;
        d.Sort();return d[Math.Clamp((int)(percentile*(d.Count-1)),0,d.Count-1)]-gap;
    }
}
public static class BodyPose {
    static bool Valid(Vector3 p)=>float.IsFinite(p.X)&&float.IsFinite(p.Y)&&float.IsFinite(p.Z)&&p.LengthSquared()<100;
    public static bool TryFrame(Vector3 pelvis,Vector3 neck,Vector3 left,Vector3 right,out Vector3 center,out Quaternion rotation){
        center=default;rotation=Quaternion.Identity;
        if(!Valid(pelvis)||!Valid(neck)||!Valid(left)||!Valid(right))return false;
        var up=neck-pelvis;var across=left-right;
        if(up.LengthSquared()<.01f||across.LengthSquared()<.005f)return false;
        var y=Vector3.Normalize(up);
        var x=across-y*Vector3.Dot(across,y);
        if(x.LengthSquared()<.003f)return false;
        x=Vector3.Normalize(x);var z=Vector3.Normalize(Vector3.Cross(x,y));
        y=Vector3.Cross(z,x);
        center=Vector3.Lerp(pelvis,neck,.65f);
        rotation=Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1)));
        return true;
    }
}
