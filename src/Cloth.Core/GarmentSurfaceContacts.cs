using System.Numerics;
namespace XIVClothPhysics;

// Discrete segment-to-triangle capsule contact. No CCD or body mesh access.
public static class GarmentSurfaceContacts {
    public const int MaxFaces=4000;
    public readonly record struct Closest(Vector3 Barycentric,Vector3 Surface,Vector3 Axis,float Distance);
    public readonly record struct Evidence(int MovablePairs,int BlockedPairs,float MovableDepth,float BlockedDepth);
    static float Clamp(float x)=>Math.Clamp(x,0,1);
    static Vector3 BaryPoint(Vector3 a,Vector3 b,Vector3 c,Vector3 w)=>a*w.X+b*w.Y+c*w.Z;
    static bool FaceBary(Vector3 p,Vector3 a,Vector3 b,Vector3 c,out Vector3 w){
        var u=b-a;var v=c-a;var d=p-a;
        float uu=Vector3.Dot(u,u),uv=Vector3.Dot(u,v),vv=Vector3.Dot(v,v),du=Vector3.Dot(d,u),dv=Vector3.Dot(d,v);
        float det=uu*vv-uv*uv;
        if(det<=1e-20f){w=default;return false;}
        float y=(vv*du-uv*dv)/det,z=(uu*dv-uv*du)/det,x=1-y-z;
        if(x< -1e-5f||y< -1e-5f||z< -1e-5f){w=default;return false;}
        w=Vector3.Max(new(x,y,z),Vector3.Zero);w/=w.X+w.Y+w.Z;return true;
    }
    static void SegmentPair(Vector3 a,Vector3 b,Vector3 c,Vector3 d,out float s,out float t){
        var u=b-a;var v=d-c;var r=a-c;
        float aa=u.LengthSquared(),ee=v.LengthSquared(),f=Vector3.Dot(v,r);
        if(aa<=1e-14f&&ee<=1e-14f){s=t=0;return;}
        if(aa<=1e-14f){s=0;t=Clamp(f/ee);return;}
        float cc=Vector3.Dot(u,r);
        if(ee<=1e-14f){t=0;s=Clamp(-cc/aa);return;}
        float bb=Vector3.Dot(u,v),den=aa*ee-bb*bb;
        s=den>1e-20f?Clamp((bb*f-cc*ee)/den):0;t=(bb*s+f)/ee;
        if(t<0){t=0;s=Clamp(-cc/aa);}else if(t>1){t=1;s=Clamp((bb-cc)/aa);}
    }
    public static Closest Measure(Vector3 a,Vector3 b,Vector3 c,Vector3 x,Vector3 y){
        float best=float.PositiveInfinity;Vector3 bw=default,bs=default,bx=default;
        void Offer(Vector3 w,Vector3 axis){
            var surface=BaryPoint(a,b,c,w);float ds=Vector3.DistanceSquared(surface,axis);
            if(ds<best){best=ds;bw=w;bs=surface;bx=axis;}
        }
        var n=Vector3.Cross(b-a,c-a);
        float n2=n.LengthSquared();
        if(n2>1e-20f){
            var delta=y-x;float den=Vector3.Dot(delta,n);
            if(MathF.Abs(den)>1e-12f){
                float t=Vector3.Dot(a-x,n)/den;
                if(t>=0&&t<=1&&FaceBary(x+delta*t,a,b,c,out var hit))Offer(hit,x+delta*t);
            }
            if(FaceBary(x-n*(Vector3.Dot(x-a,n)/n2),a,b,c,out var wx))Offer(wx,x);
            if(FaceBary(y-n*(Vector3.Dot(y-a,n)/n2),a,b,c,out var wy))Offer(wy,y);
        }
        // Includes endpoints, degenerate faces and parallel/coplanar segments.
        SegmentPair(a,b,x,y,out float s,out float t0);Offer(new(1-s,s,0),Vector3.Lerp(x,y,t0));
        SegmentPair(b,c,x,y,out s,out t0);Offer(new(0,1-s,s),Vector3.Lerp(x,y,t0));
        SegmentPair(c,a,x,y,out s,out t0);Offer(new(s,0,1-s),Vector3.Lerp(x,y,t0));
        return new(bw,bs,bx,MathF.Sqrt(best));
    }
    static bool Near(Vector3 a,Vector3 b,Vector3 c,BodyCapsule cap,float r){
        var min=Vector3.Min(a,Vector3.Min(b,c));var max=Vector3.Max(a,Vector3.Max(b,c));
        var v=new Vector3(r);var lo=Vector3.Min(cap.A,cap.B)-v;var hi=Vector3.Max(cap.A,cap.B)+v;
        return min.X<=hi.X&&max.X>=lo.X&&min.Y<=hi.Y&&max.Y>=lo.Y&&min.Z<=hi.Z&&max.Z>=lo.Z;
    }
    static float Mass(Vector3 bary,float a,float b,float c)=>a*bary.X*bary.X+b*bary.Y*bary.Y+c*bary.Z*bary.Z;
    static Vector3 AxisOffset(Vector3 point,BodyCapsule cap){
        var d=cap.B-cap.A;float l=d.LengthSquared();
        return point-(cap.A+(l>1e-12f?Clamp(Vector3.Dot(point-cap.A,d)/l):0)*d);
    }
    public static int Project(Vector3[] points,Vector3[] previous,float[] weights,Vector3[] normals,(int,int,int)[] faces,IReadOnlyList<BodyCapsule> caps,float gap,float limit){
        if(faces.Length>MaxFaces)throw new ArgumentException("Surface contact face limit (4000); disable surface contact");
        int hits=0;
        foreach(var (i,j,k) in faces){
            if(weights[i]+weights[j]+weights[k]==0)continue;
            foreach(var cap in caps){
                var a=points[i];var b=points[j];var c=points[k];float radius=cap.Radius+gap;
                if(!Near(a,b,c,cap,radius))continue;
                var m=Measure(a,b,c,cap.A,cap.B);float depth=radius-m.Distance;
                if(depth<=1e-6f)continue;
                var w=m.Barycentric;float mass=Mass(w,weights[i],weights[j],weights[k]);
                if(mass<1e-8f)continue;
                Vector3 n;
                if(m.Distance>1e-6f)n=(m.Surface-m.Axis)/m.Distance;
                else{
                    // At zero separation only, prefer the previous barycentric
                    // location. Current capsule, not a swept contact history.
                    n=AxisOffset(BaryPoint(previous[i],previous[j],previous[k],w),cap);
                    if(n.LengthSquared()<1e-12f){
                        n=Vector3.Cross(b-a,c-a);var axis=cap.B-cap.A;float l=axis.LengthSquared();
                        if(l>1e-12f)n-=axis*(Vector3.Dot(n,axis)/l);
                        if(n.LengthSquared()<1e-12f)n=l>1e-12f?Vector3.Cross(axis,MathF.Abs(axis.X)<.7f*MathF.Sqrt(l)?Vector3.UnitX:Vector3.UnitY):Vector3.UnitZ;
                    }
                    n=Vector3.Normalize(n);
                }
                float wi=weights[i]*w.X,wj=weights[j]*w.Y,wk=weights[k]*w.Z;
                float lambda=Math.Min(depth/mass,limit/Math.Max(wi,Math.Max(wj,wk)));
                var di=n*(wi*lambda);var dj=n*(wj*lambda);var dk=n*(wk*lambda);
                points[i]+=di;points[j]+=dj;points[k]+=dk;
                normals[i]+=di;normals[j]+=dj;normals[k]+=dk;hits++;
            }
        }
        return hits;
    }
    public static Evidence Inspect(Vector3[] points,float[] weights,(int,int,int)[] faces,IReadOnlyList<BodyCapsule> caps,float gap){
        if(faces.Length>MaxFaces)throw new ArgumentException("Surface contact face limit (4000)");
        int movable=0,blocked=0;float md=0,bd=0;
        foreach(var (i,j,k) in faces)foreach(var cap in caps){
            float r=cap.Radius+gap;var a=points[i];var b=points[j];var c=points[k];
            if(!Near(a,b,c,cap,r))continue;
            var m=Measure(a,b,c,cap.A,cap.B);float depth=r-m.Distance;
            if(depth<=1e-5f)continue;
            if(Mass(m.Barycentric,weights[i],weights[j],weights[k])<1e-8f){blocked++;bd=Math.Max(bd,depth);}
            else{movable++;md=Math.Max(md,depth);}
        }
        return new(movable,blocked,md,bd);
    }
}
