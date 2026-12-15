using System.Numerics;
namespace XIVClothPhysics;

// 0.5.27 cloth-feel options. Each switch can be turned off to get the
// 0.5.26 behaviour back. Pure settings + small helpers; no game access.
public sealed class GarmentFeel {
    // Animation guide stops holding the hem against gravity when the pelvis
    // is upside down (handstand) or lying, so the skirt can fall.
    public bool GravityAwareGuide=true;
    public float InvertedHemFollow=.15f;
    // Away from the waist the fabric never gets shorter than its real length
    // (no rubbery shrinking, so it wrinkles); it may still lengthen where the
    // skinning stretches it over a leg (0.5.28: avoids taut cut-through).
    public bool RestLengthStretch=true;
    // Cloth resists stretching but gives way when squashed, so it wrinkles.
    public bool CompressionSoft=true;
    public float CompressionCompliance=1e-4f;
    // Bend slider maps logarithmically onto a usable compliance range.
    public bool RemapBend=true;
    // Long-range attachment: no node may drift further from its nearest
    // waist pin than the path along the fabric (with slack).
    public bool Tether=true;
    public float TetherSlack=1.1f;
    public void Sanitize(){
        static float S(float v,float lo,float hi,float d)=>float.IsFinite(v)?Math.Clamp(v,lo,hi):d;
        InvertedHemFollow=S(InvertedHemFollow,0,1,.15f);
        CompressionCompliance=S(CompressionCompliance,1e-7f,1e-2f,1e-4f);
        TetherSlack=S(TetherSlack,1,2,1.1f);
    }
    // 0 when the pelvis up axis points up, 1 when it is inverted past ~110°.
    public static float Inversion(Quaternion q)=>Inversion(q,Vector3.UnitY);
    public static float Inversion(Quaternion q,Vector3 worldUp){
        float up=Vector3.Dot(Vector3.Transform(Vector3.UnitY,q),worldUp);
        float t=Math.Clamp((.5f-up)/.8f,0,1);
        return t*t*(3-2*t);
    }
    // Bend 1 = stiff card (≈0.01 relative compliance at 120 Hz), 0 = very soft.
    public static float BendCompliance(float bend)=>1e-6f*MathF.Pow(10,4*(1-Math.Clamp(bend,0,1)));
    public static float Smooth(float a,float b,float x){float t=Math.Clamp((x-a)/(b-a),0,1);return t*t*(3-2*t);}
}
