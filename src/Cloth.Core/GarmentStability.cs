using System.Numerics;
namespace XIVClothPhysics;

// Optional preview stabilization. No upright constraint when the pelvis is horizontal/inverted.
public sealed class GarmentStability {
    public float VerticalInertia=.35f,RotationInertia=.35f,Recovery=12f,MaxLagSpeed=1.5f;
    public void Sanitize(){
        static float Safe(float v,float lo,float hi,float fallback)=>float.IsFinite(v)?Math.Clamp(v,lo,hi):fallback;
        VerticalInertia=Safe(VerticalInertia,0,1,.35f);RotationInertia=Safe(RotationInertia,0,1,.35f);
        Recovery=Safe(Recovery,0,40,12);MaxLagSpeed=Safe(MaxLagSpeed,.1f,4,1.5f);
    }
    public static Vector3 Limit(Vector3 v,float max){
        float n=v.Length();return n>max?v*(max/n):v;
    }
    public Vector3 Carry(Vector3 point,Vector3 oldOrigin,Vector3 newOrigin,Quaternion dq,float inertia,float dt){
        var offset=point-oldOrigin;
        var rotational=Vector3.Transform(offset,dq)-offset;
        var translation=newOrigin-oldOrigin;
        var lag=translation*inertia;
        lag.Y*=VerticalInertia;
        lag+=rotational*(inertia*RotationInertia);
        // Carry the pose change minus a bounded inertial lag. This caps injected
        // relative velocity, not the actual actor transform.
        return point+translation+rotational-Limit(lag,MaxLagSpeed*dt);
    }
    public Vector3 Restore(Vector3 p,Vector3 target,Quaternion q,float dt){
        // Recovery is intentionally weak and reduced on seated/horizontal poses.
        // Only an upright frame gets an additional inverted-hem correction.
        float upright=Math.Clamp((Vector3.Dot(Vector3.Transform(Vector3.UnitY,q),Vector3.UnitY)-.35f)/.65f,0,1);
        var d=target-p;
        return Limit(d*(Recovery*(.2f+.8f*upright)*dt*dt),.002f);
    }
    public static bool IsStandingReference(Vector3 hip,Vector3 neck,Vector3 leftFoot,Vector3 rightFoot){
        var up=neck-hip;var left=hip-leftFoot;var right=hip-rightFoot;
        if(!float.IsFinite(up.LengthSquared())||!float.IsFinite(left.LengthSquared())||!float.IsFinite(right.LengthSquared())||
           up.LengthSquared()<.01f||left.LengthSquared()<.04f||right.LengthSquared()<.04f)return false;
        return Vector3.Normalize(up).Y>.75f&&left.Y>.2f&&right.Y>.2f;
    }
}
