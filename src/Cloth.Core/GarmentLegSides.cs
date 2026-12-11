using System.Numerics;
namespace XIVClothPhysics;

// 0.5.58: soft cloth pushed deep into a thigh can cross the leg's centre line;
// from there the nearest skin (and the capsule core) is on the far side and
// pushes it out between the legs. Each particle remembers on which side of
// each leg segment it last was while clearly outside; if it turns up inside
// the leg on the opposite side, it is put back out on the remembered side.
// Sides are stored in a frame made from the leg axis and the pelvis forward
// direction, so they follow the leg as it moves.
public sealed class GarmentLegSides {
    Vector2[] side=[];bool[] known=[];int legs;
    public int Corrected {get;private set;}
    public float RootReach {get;set;}=.3f;
    // 0.5.59: closest distance between segment p-q and a capsule axis.
    public static float SegmentDistance(Vector3 p,Vector3 q,BodyCapsule c){
        var d1=q-p;var d2=c.B-c.A;var r=p-c.A;
        float a=Vector3.Dot(d1,d1),e=Vector3.Dot(d2,d2),f=Vector3.Dot(d2,r);float s,t;
        if(a<1e-10f&&e<1e-10f)return r.Length();
        if(a<1e-10f){s=0;t=Math.Clamp(f/e,0,1);}
        else{
            float cc=Vector3.Dot(d1,r);
            if(e<1e-10f){t=0;s=Math.Clamp(-cc/a,0,1);}
            else{
                float b=Vector3.Dot(d1,d2),den=a*e-b*b;
                s=den>1e-10f?Math.Clamp((b*f-cc*e)/den,0,1):0;
                t=(b*s+f)/e;
                if(t<0){t=0;s=Math.Clamp(-cc/a,0,1);}else if(t>1){t=1;s=Math.Clamp((b-cc)/a,0,1);}
            }
        }
        return Vector3.Distance(p+d1*s,c.A+d2*t);
    }
    public void Clear(){Array.Clear(known);Corrected=0;}
    static (Vector3 U,Vector3 E1,Vector3 E2) Frame(BodyCapsule c,Vector3 forward){
        var u=c.B-c.A;float l=u.Length();u=l>1e-6f?u/l:Vector3.UnitY;
        var e1=forward-u*Vector3.Dot(forward,u);
        if(e1.LengthSquared()<1e-6f){e1=Vector3.Cross(u,Vector3.UnitX);if(e1.LengthSquared()<1e-6f)e1=Vector3.Cross(u,Vector3.UnitZ);}
        e1=Vector3.Normalize(e1);return (u,e1,Vector3.Cross(u,e1));
    }
    // capsules: full (skin-sized) leg segments in solver space; forward: pelvis forward.
    // The side is learnt while a particle is in the outer part of the leg or
    // outside it (cloth sliding around the skin keeps updating it); only a
    // particle deep inside (below deep * radius) on the other side is moved.
    public int Apply(Vector3[] p,Vector3[] prev,Vector3[] v,float[] w,IReadOnlyList<BodyCapsule> capsules,Vector3 forward,float gap,float deep=.7f,float flip=0f){
        Corrected=0;
        if(capsules.Count==0)return 0;
        if(legs!=capsules.Count||known.Length!=p.Length*capsules.Count){legs=capsules.Count;side=new Vector2[p.Length*legs];known=new bool[p.Length*legs];}
        for(int j=0;j<legs;j++){
            var c=capsules[j];var (u,e1,e2)=Frame(c,forward);
            var axis=c.B-c.A;float len2=axis.LengthSquared();if(len2<1e-8f)continue;
            for(int i=0;i<p.Length;i++){
                if(w[i]<=0)continue;
                float t=Vector3.Dot(p[i]-c.A,axis)/len2;
                // 0.5.59: include the thigh root (just above the hip joint),
                // where a front panel crossed to behind the thigh.
                if(t<-RootReach||t>1)continue;
                var centre=c.A+axis*Math.Max(t,0);var r=p[i]-centre;
                var planar=new Vector2(Vector3.Dot(r,e1),Vector3.Dot(r,e2));float dist=planar.Length();
                int k=i*legs+j;
                if(dist>=c.Radius*deep){if(dist>1e-5f){side[k]=planar/dist;known[k]=true;}continue;}
                if(!known[k])continue;
                if(dist>1e-5f&&Vector2.Dot(planar/dist,side[k])>flip)continue;   // inside, but on its own side
                var outward=e1*side[k].X+e2*side[k].Y;
                p[i]=centre+outward*(c.Radius+gap);prev[i]=p[i];v[i]=Vector3.Zero;Corrected++;
            }
        }
        return Corrected;
    }
}
