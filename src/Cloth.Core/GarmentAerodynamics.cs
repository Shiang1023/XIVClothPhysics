using System.Numerics;
namespace XIVClothPhysics;

// Two-sided, quasi-steady aerodynamic pressure and tangential drag.
// Bind area gives lumped mass; no fluid, occlusion, or pressure-volume solver.
public sealed class GarmentAirSettings {
    public float Density=.12f,Pressure=1.2f,TangentialDrag=.08f,MaxAcceleration=25f,MaxAirSpeed=8f;
    public float WindX,WindY,WindZ;
    public Vector3 Wind=>new(WindX,WindY,WindZ);
    public void Sanitize(){
        static float S(float x,float lo,float hi,float fallback)=>float.IsFinite(x)?Math.Clamp(x,lo,hi):fallback;
        Density=S(Density,.03f,1,.12f);Pressure=S(Pressure,0,2,1.2f);TangentialDrag=S(TangentialDrag,0,.5f,.08f);
        MaxAcceleration=S(MaxAcceleration,1,60,25);MaxAirSpeed=S(MaxAirSpeed,1,15,8);
        WindX=S(WindX,-5,5,0);WindY=S(WindY,-5,5,0);WindZ=S(WindZ,-5,5,0);
    }
}
public sealed class GarmentAerodynamics {
    readonly (int,int,int)[] faces;
    readonly float[] bindArea;
    readonly Vector3[] force;
    public readonly record struct Evidence(int ActiveFaces,float MaxRelativeAirSpeed,float MaxAcceleration,float MeanVerticalAcceleration,int LimitedNodes);
    public Evidence Last {get;private set;}
    public GarmentAerodynamics(Vector3[] rest,(int,int,int)[] faces){
        this.faces=faces;bindArea=new float[rest.Length];force=new Vector3[rest.Length];
        foreach(var (a,b,c) in faces){
            float share=Vector3.Cross(rest[b]-rest[a],rest[c]-rest[a]).Length()/6;
            bindArea[a]+=share;bindArea[b]+=share;bindArea[c]+=share;
        }
    }
    public void Clear()=>Last=default;
    public void Compute(Vector3[] positions,Vector3[] velocity,float[] weights,GarmentAirSettings s,Vector3[] acceleration){
        s.Sanitize();Array.Clear(force);Array.Clear(acceleration);
        int active=0,limited=0,count=0;float maxSpeed=0,maxAccel=0,sumY=0;
        foreach(var (a,b,c) in faces){
            if(weights[a]+weights[b]+weights[c]<=0)continue;
            var normal=Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);
            float twiceArea=normal.Length();if(twiceArea<1e-10f||!float.IsFinite(twiceArea))continue;
            normal/=twiceArea;
            var air=GarmentStability.Limit(s.Wind-(velocity[a]+velocity[b]+velocity[c])/3,s.MaxAirSpeed);
            float speed=air.Length();maxSpeed=Math.Max(maxSpeed,speed);
            float vn=Vector3.Dot(air,normal);
            var tangent=air-vn*normal;
            // F = 0.5 * rho_air * area * (Cn * vn |vn| n + Ct * |vt| vt).
            // Independent of triangle winding; force acts with relative flow.
            var share=(normal*(s.Pressure*vn*MathF.Abs(vn))+tangent*(s.TangentialDrag*tangent.Length()))*(.5f*1.225f*twiceArea/6);
            if(share.LengthSquared()<1e-16f)continue;
            force[a]+=share;force[b]+=share;force[c]+=share;active++;
        }
        for(int i=0;i<weights.Length;i++){
            if(weights[i]<=0||bindArea[i]<1e-10f)continue;
            var a=force[i]/(bindArea[i]*s.Density);
            if(a.Length()>s.MaxAcceleration)limited++;
            a=GarmentStability.Limit(a,s.MaxAcceleration);acceleration[i]=a;
            maxAccel=Math.Max(maxAccel,a.Length());sumY+=a.Y;count++;
        }
        Last=new(active,maxSpeed,maxAccel,count>0?sumY/count:0,limited);
    }
}
