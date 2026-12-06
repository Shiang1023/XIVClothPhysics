using System.Numerics;
namespace XIVClothPhysics;

// Optional animation-guided dynamics. Contacts run AFTER the soft guide,
// so this is not a final-position blend that can undo collision projection.
public sealed class GarmentAnimationGuide {
    public bool PosedLengths,Regional,ContactAware;
    public float ContactFadeDepth=.015f,ContactRecovery=.25f;
    // Suppress animation immediately when its target enters a proxy, then
    // restore influence gradually once it clears. Does not modify fixed pins.
    public float ContactWeight(float depth){
        float t=Math.Clamp(depth/ContactFadeDepth,0,1);
        return 1-t*t*(3-2*t);
    }
    public float RecoverContactWeight(float previous,float requested,float dt)=>
        requested<=previous?requested:requested+(previous-requested)*MathF.Exp(-dt/ContactRecovery);
    // Multipliers of global animation follow; fixed particles are handled separately.
    public float NearAnchor=1f,Hem=.10f,TransitionPower=1f,HemMetric=1f;
    // Separate retention of the already bounded animated distance reference.
    // Bend constraints are opposite-vertex distances, not dihedral angles.
    public bool SeparateHemMetrics;
    public float HemStretchMetric=1f,HemBendMetric=.35f;
    public float MetricRetention(float distance,bool bending){
        if(!Regional)return 1;
        float t=Math.Clamp(distance,0,1);t=t*t*(3-2*t);
        float hem=SeparateHemMetrics?(bending?HemBendMetric:HemStretchMetric):HemMetric;
        return 1-(1-hem)*t;
    }
    public float Influence(float distance){
        if(!Regional)return 1;
        float t=MathF.Pow(Math.Clamp(distance,0,1),TransitionPower);
        t=t*t*(3-2*t);
        return NearAnchor+(Hem-NearAnchor)*t;
    }
    public float Metric(float length,float rest,float distance,bool bending=false){
        if(!Regional)return length;
        float t=Math.Clamp(distance,0,1);t=t*t*(3-2*t);
        float hem=SeparateHemMetrics?(bending?HemBendMetric:HemStretchMetric):HemMetric;
        return length+(rest-length)*(1-hem)*t;
    }
    public float ReferenceLength(float rest,float posed,bool bending){
        // Experimental: use the animation metric directly, with only a numeric
        // floor and a conservative upper guard, rather than a rest-biased blend.
        if(PosedLengths)return Math.Clamp(posed,Math.Max(1e-7f,rest*.05f),rest*4f);
        return Length(rest,posed,bending?BendBlend:StretchBlend,bending?.25f:.8f,bending?2f:1.25f);
    }
    public float Follow=.65f,StretchBlend=.25f,BendBlend=.8f,SoftDistance=.08f;
    public void Sanitize(){
        static float S(float v,float lo,float hi,float d)=>float.IsFinite(v)?Math.Clamp(v,lo,hi):d;
        ContactFadeDepth=S(ContactFadeDepth,.002f,.06f,.015f);
        ContactRecovery=S(ContactRecovery,.05f,2,.25f);
        NearAnchor=S(NearAnchor,0,1,1);Hem=S(Hem,0,NearAnchor,.10f);
        TransitionPower=S(TransitionPower,.25f,4,1);HemMetric=S(HemMetric,0,1,1);
        HemStretchMetric=S(HemStretchMetric,0,1,1);HemBendMetric=S(HemBendMetric,0,1,.35f);
        Follow=S(Follow,0,1,.65f);StretchBlend=S(StretchBlend,0,1,.25f);
        BendBlend=S(BendBlend,0,1,.8f);SoftDistance=S(SoftDistance,.02f,.25f,.08f);
    }
    public static float Length(float rest,float posed,float blend,float low,float high)=>
        rest+(Math.Clamp(posed,rest*low,rest*high)-rest)*blend;
    public Vector3 CarryDelta(Vector3 prev,Vector3 next,float influence=1)=>GarmentStability.Limit((next-prev)*(Follow*influence),.035f);
    public Vector3 Correction(Vector3 p,Vector3 target,float dt,int iterations,float influence=1){
        float follow=Follow*influence;
        if(follow<=0)return Vector3.Zero;
        var d=target-p;float len=d.Length();if(len<1e-8f)return Vector3.Zero;
        float rate=follow*(8+72*follow);
        float fraction=1-MathF.Exp(-rate*dt/iterations);
        // Soft leash, not a hard distance limit: collisions and inextensibility
        // can legitimately keep particles further from their animated targets.
        float excess=Math.Max(0,len-SoftDistance);
        float amount=Math.Min(len,len*fraction+excess*follow*.35f/iterations);
        return GarmentStability.Limit(d*(amount/len),.015f);
    }
}
