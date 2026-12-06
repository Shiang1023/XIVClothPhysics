using System.Numerics;
namespace XIVClothPhysics;

// Local unsigned area band and optional rest-crease reinforcement.
// No global shape matching, outward force, or inversion guarantee.
public sealed class GarmentShapeSettings {
    public bool AreaEnabled=true;
    public float AreaStiffness=.75f,MinAreaRatio=.85f,MaxAreaRatio=1.25f;
    public float CreaseBoost=2f;
    public void Sanitize(){
        static float S(float v,float lo,float hi,float fallback)=>float.IsFinite(v)?Math.Clamp(v,lo,hi):fallback;
        AreaStiffness=S(AreaStiffness,0,1,.75f);MinAreaRatio=S(MinAreaRatio,.5f,1,.85f);
        MaxAreaRatio=S(MaxAreaRatio,1,4,1.25f);CreaseBoost=S(CreaseBoost,0,5,2);
    }
    public static float CreaseWeight(float angle){
        float t=Math.Clamp((MathF.Abs(angle)*180/MathF.PI-20)/50,0,1);return t*t*(3-2*t);
    }
}
public sealed class GarmentArea(int a,int b,int c,float restArea) {
    public readonly int A=a,B=b,C=c;
    public readonly float RestArea=restArea;
    float lowerLambda,upperLambda;
    public void Begin(){lowerLambda=upperLambda=0;}
    public static float Measure(Vector3 a,Vector3 b,Vector3 c)=>.5f*Vector3.Cross(b-a,c-a).Length();
    public float Ratio(Vector3[] p)=>Measure(p[A],p[B],p[C])/RestArea;
    public bool Solve(Vector3[] p,float[] w,float min,float max,float alpha,float maxShift){
        var a=p[A];var b=p[B];var c=p[C];var cross=Vector3.Cross(b-a,c-a);
        float length=cross.Length();
        if(!float.IsFinite(length)||length<1e-10f||!float.IsFinite(RestArea)||RestArea<1e-8f)return false;
        float area=length*.5f, scale=1/MathF.Sqrt(RestArea);
        var n=cross/length;
        var ga=Vector3.Cross(b-c,n)*(.5f*scale);
        var gb=Vector3.Cross(c-a,n)*(.5f*scale);
        var gc=Vector3.Cross(a-b,n)*(.5f*scale);
        // Unilateral XPBD: area >= min or area <= max. Clear the opposite
        // multiplier when crossing the band to avoid stale opposing impulses.
        float sign,Cvalue,lambda;
        bool lower=area<min*RestArea;
        if(lower){upperLambda=0;sign=1;Cvalue=(area-min*RestArea)*scale;lambda=lowerLambda;}
        else if(area>max*RestArea){lowerLambda=0;sign=-1;Cvalue=(max*RestArea-area)*scale;lambda=upperLambda;}
        else {lowerLambda=upperLambda=0;return true;}
        float wa=w[A],wb=w[B],wc=w[C];
        float denom=wa*ga.LengthSquared()+wb*gb.LengthSquared()+wc*gc.LengthSquared()+alpha;
        if(!float.IsFinite(denom)||denom<1e-8f)return false;
        float dl=Math.Max(0,lambda+(-Cvalue-alpha*lambda)/denom)-lambda;
        float peak=MathF.Abs(dl)*Math.Max(wa*ga.Length(),Math.Max(wb*gb.Length(),wc*gc.Length()));
        if(!float.IsFinite(peak))return false;
        if(peak>maxShift)dl*=maxShift/peak;
        if(lower)lowerLambda+=dl;else upperLambda+=dl;
        p[A]+=wa*dl*sign*ga;p[B]+=wb*dl*sign*gb;p[C]+=wc*dl*sign*gc;
        return true;
    }
}
