using System.Numerics;
namespace XIVClothPhysics;

// Optional animation-guided dynamics. Contacts run AFTER the soft guide,
// so this is not a final-position blend that can undo collision projection.
public sealed class GarmentAnimationGuide {
    public bool PosedLengths;
    public float ReferenceLength(float rest,float posed,bool bending){
        // Experimental: use the animation metric directly, with only a numeric
        // floor and a conservative upper guard, rather than a rest-biased blend.
        if(PosedLengths)return Math.Clamp(posed,Math.Max(1e-7f,rest*.05f),rest*4f);
        return Length(rest,posed,bending?BendBlend:StretchBlend,bending?.25f:.8f,bending?2f:1.25f);
    }
    public float Follow=.65f,StretchBlend=.25f,BendBlend=.8f,SoftDistance=.08f;
    public void Sanitize(){
        static float S(float v,float lo,float hi,float d)=>float.IsFinite(v)?Math.Clamp(v,lo,hi):d;
        Follow=S(Follow,0,1,.65f);StretchBlend=S(StretchBlend,0,1,.25f);
        BendBlend=S(BendBlend,0,1,.8f);SoftDistance=S(SoftDistance,.02f,.25f,.08f);
    }
    public static float Length(float rest,float posed,float blend,float low,float high)=>
        rest+(Math.Clamp(posed,rest*low,rest*high)-rest)*blend;
    public Vector3 CarryDelta(Vector3 prev,Vector3 next)=>GarmentStability.Limit((next-prev)*Follow,.035f);
    public Vector3 Correction(Vector3 p,Vector3 target,float dt,int iterations){
        if(Follow<=0)return Vector3.Zero;
        var d=target-p;float len=d.Length();if(len<1e-8f)return Vector3.Zero;
        float rate=Follow*(8+72*Follow);
        float fraction=1-MathF.Exp(-rate*dt/iterations);
        // Soft leash, not a hard distance limit: collisions and inextensibility
        // can legitimately keep particles further from their animated targets.
        float excess=Math.Max(0,len-SoftDistance);
        float amount=Math.Min(len,len*fraction+excess*Follow*.35f/iterations);
        return GarmentStability.Limit(d*(amount/len),.015f);
    }
}
