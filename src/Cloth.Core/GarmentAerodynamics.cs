using System.Numerics;
namespace XIVClothPhysics;

// Two-sided, quasi-steady aerodynamic pressure and tangential drag.
// Bind area gives lumped mass; no fluid, occlusion, or pressure-volume solver.
public sealed class GarmentAirSettings {
    public float Density=.12f,Pressure=1.2f,TangentialDrag=.08f,MaxAcceleration=25f,MaxAirSpeed=8f;
    public float WindX,WindY,WindZ;
    public bool FilterInput=true;
    public float InputTimeConstant=.045f;
    public Vector3 Wind=>new(WindX,WindY,WindZ);
    public void Sanitize(){
        static float S(float x,float lo,float hi,float fallback)=>float.IsFinite(x)?Math.Clamp(x,lo,hi):fallback;
        Density=S(Density,.03f,1,.12f);Pressure=S(Pressure,0,2,1.2f);TangentialDrag=S(TangentialDrag,0,.5f,.08f);
        MaxAcceleration=S(MaxAcceleration,1,60,25);MaxAirSpeed=S(MaxAirSpeed,1,15,8);
        InputTimeConstant=S(InputTimeConstant,.01f,.2f,.045f);
        WindX=S(WindX,-5,5,0);WindY=S(WindY,-5,5,0);WindZ=S(WindZ,-5,5,0);
    }
}
// Filter the bounded relative-flow estimate, never alter cloth positions.
// Rejected discontinuous samples decay toward ambient-only flow.
public sealed class GarmentAirInput {
    readonly Vector3[] filtered;
    bool initialized;
    public GarmentAirInput(int count){filtered=new Vector3[count];}
    public void Reset(){initialized=false;Array.Clear(filtered);}
    public float RawMaxSpeed {get;private set;}
    public float FilteredMaxSpeed {get;private set;}
    public bool Rejected {get;private set;}
    public void Apply(Vector3[] velocities,GarmentAirSettings settings,float dt,bool discontinuity){
        settings.Sanitize();RawMaxSpeed=FilteredMaxSpeed=0;Rejected=discontinuity&&settings.FilterInput;
        if(!settings.FilterInput){Reset();return;}
        float alpha=1-MathF.Exp(-dt/settings.InputTimeConstant);
        for(int i=0;i<velocities.Length;i++){
            var relative=settings.Wind-velocities[i];
            RawMaxSpeed=Math.Max(RawMaxSpeed,relative.Length());
            var input=GarmentStability.Limit(Rejected?settings.Wind:relative,settings.MaxAirSpeed);
            filtered[i]=initialized?Vector3.Lerp(filtered[i],input,alpha):input;
            filtered[i]=GarmentStability.Limit(filtered[i],settings.MaxAirSpeed);
            velocities[i]=settings.Wind-filtered[i];
            FilteredMaxSpeed=Math.Max(FilteredMaxSpeed,filtered[i].Length());
        }
        initialized=true;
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
