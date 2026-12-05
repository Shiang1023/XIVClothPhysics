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
    public static BodyCapsule[] FromBones(Vector3 leftHip,Vector3 rightHip,Vector3 leftKnee,Vector3 rightKnee,Vector3 leftAnkle,Vector3 rightAnkle,
        Vector3 garmentLo,Vector3 garmentHi,float thigh,float calf,float pelvis,float offset){
        var bones=new[]{leftHip,rightHip,leftKnee,rightKnee,leftAnkle,rightAnkle};
        if(bones.Any(p=>!float.IsFinite(p.LengthSquared())||p.LengthSquared()>100))throw new ArgumentException("Invalid bone positions");
        float hips=Vector3.Distance(leftHip,rightHip);
        if(hips<.045f||hips>.45f)throw new ArgumentException("Hip spacing outside preview range");
        foreach(var length in new[]{Vector3.Distance(leftHip,leftKnee),Vector3.Distance(rightHip,rightKnee),Vector3.Distance(leftKnee,leftAnkle),Vector3.Distance(rightKnee,rightAnkle)})
            if(length<.1f||length>.85f)throw new ArgumentException("Leg bone length outside preview range");
        var center=(leftHip+rightHip)*.5f;var top=new Vector3((garmentLo.X+garmentHi.X)*.5f,garmentHi.Y,(garmentLo.Z+garmentHi.Z)*.5f);
        if(Vector3.Distance(center,top)>.4f)throw new ArgumentException("Bone and garment coordinates do not align");
        var delta=new Vector3(0,offset,0);
        return [new(leftHip+delta,rightHip+delta,pelvis),new(leftHip+delta,leftKnee+delta,thigh),new(rightHip+delta,rightKnee+delta,thigh),
            new(leftKnee+delta,leftAnkle+delta,calf),new(rightKnee+delta,rightAnkle+delta,calf)];
    }
}
