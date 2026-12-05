using System.Numerics;
namespace XIVClothPhysics;
public static class GarmentLegProxy {
    public static BodyCapsule[] Synthetic(Vector3 lo,Vector3 hi,float phase,float thigh,float calf,float pelvis,float offset){
        float x=(lo.X+hi.X)*.5f,z=(lo.Z+hi.Z)*.5f,top=hi.Y+offset,half=Math.Clamp((hi.X-lo.X)*.20f,.045f,.11f);
        var left=new Vector3(x-half,top-.035f,z);var right=new Vector3(x+half,top-.035f,z);
        var result=new List<BodyCapsule>{new(left,right,pelvis)};
        for(int i=0;i<2;i++){
            var hip=i==0?left:right;float swing=phase*(i==0?1:-1);
            var knee=hip+new Vector3(0,-.34f*MathF.Cos(swing),.34f*MathF.Sin(swing));
            var ankle=knee+new Vector3(0,-.31f,.05f*MathF.Sin(swing));
            result.Add(new(hip,knee,thigh));result.Add(new(knee,ankle,calf));
        }
        return result.ToArray();
    }
    // FFXIV b/c form a double knee; d is the foot/ankle endpoint.
    public static BodyCapsule[] FromDoubleKnees(Vector3 leftHip,Vector3 rightHip,Vector3 leftB,Vector3 rightB,Vector3 leftC,Vector3 rightC,Vector3 leftD,Vector3 rightD,
        Vector3 garmentLo,Vector3 garmentHi,float thigh,float calf,float pelvis,float offset){
        var points=new[]{leftHip,rightHip,leftB,rightB,leftC,rightC,leftD,rightD};
        if(points.Any(p=>!float.IsFinite(p.LengthSquared())||p.LengthSquared()>100))throw new ArgumentException("Invalid double-knee bone positions");
        float abL=Vector3.Distance(leftHip,leftB),abR=Vector3.Distance(rightHip,rightB);
        float bcL=Vector3.Distance(leftB,leftC),bcR=Vector3.Distance(rightB,rightC);
        float cdL=Vector3.Distance(leftC,leftD),cdR=Vector3.Distance(rightC,rightD);
        if(abL<.1f||abL>.85f||abR<.1f||abR>.85f||cdL<.1f||cdL>.85f||cdR<.1f||cdR>.85f||bcL>.18f||bcR>.18f)
            throw new ArgumentException($"Unexpected double-knee segment lengths: L a-b {abL:F3}, b-c {bcL:F3}, c-d {cdL:F3}; R a-b {abR:F3}, b-c {bcR:F3}, c-d {cdR:F3} m");
        return FromBones(leftHip,rightHip,(leftB+leftC)*.5f,(rightB+rightC)*.5f,leftD,rightD,
            garmentLo,garmentHi,thigh,calf,pelvis,offset);
    }
    public static BodyCapsule[] FromBones(Vector3 leftHip,Vector3 rightHip,Vector3 leftKnee,Vector3 rightKnee,Vector3 leftAnkle,Vector3 rightAnkle,
        Vector3 garmentLo,Vector3 garmentHi,float thigh,float calf,float pelvis,float offset){
        var bones=new[]{leftHip,rightHip,leftKnee,rightKnee,leftAnkle,rightAnkle};
        if(bones.Any(p=>!float.IsFinite(p.LengthSquared())||p.LengthSquared()>100))throw new ArgumentException("Invalid bone positions");
        float hips=Vector3.Distance(leftHip,rightHip);
        if(hips<.045f||hips>.45f)throw new ArgumentException("Hip spacing outside preview range");
        var lengths=new[]{Vector3.Distance(leftHip,leftKnee),Vector3.Distance(rightHip,rightKnee),Vector3.Distance(leftKnee,leftAnkle),Vector3.Distance(rightKnee,rightAnkle)};
        if(lengths.Any(length=>length<.1f||length>.85f))
            throw new ArgumentException($"Leg bone length outside preview range: L thigh {lengths[0]:F3}, R thigh {lengths[1]:F3}, L calf {lengths[2]:F3}, R calf {lengths[3]:F3} m");
        var center=(leftHip+rightHip)*.5f;var top=new Vector3((garmentLo.X+garmentHi.X)*.5f,garmentHi.Y,(garmentLo.Z+garmentHi.Z)*.5f);
        if(Vector3.Distance(center,top)>.4f)throw new ArgumentException("Bone and garment coordinates do not align");
        var delta=new Vector3(0,offset,0);
        return [new(leftHip+delta,rightHip+delta,pelvis),new(leftHip+delta,leftKnee+delta,thigh),new(rightHip+delta,rightKnee+delta,thigh),
            new(leftKnee+delta,leftAnkle+delta,calf),new(rightKnee+delta,rightAnkle+delta,calf)];
    }
}
