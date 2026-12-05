using System.Numerics;
namespace XIVClothPhysics;

// Explicit standing-pose calibration. Translates the garment frame with model-space hip motion.
// Not a full skeleton skinning transform; no rotation/scale fitting.
public sealed class GarmentPoseAlignment {
    public readonly record struct RigidFrame(Vector3 Translation,Quaternion Rotation){
        public Vector3 Apply(Vector3 p)=>Vector3.Transform(p,Rotation)+Translation;
        public Vector3 Unpose(Vector3 p)=>Vector3.Transform(p-Translation,Quaternion.Conjugate(Rotation));
    }
    public Quaternion? ReferenceRotation {get;private set;}
    public RigidFrame Frame {get;private set;}=new(Vector3.Zero,Quaternion.Identity);
    public float AttemptedDelta {get;private set;}
    public Vector3? ReferenceHip {get;private set;}
    public Vector3 Delta {get;private set;}
    public float RawDistance {get;private set;}
    public void Clear(){ReferenceHip=null;ReferenceRotation=null;Delta=Vector3.Zero;RawDistance=0;AttemptedDelta=0;Frame=new(Vector3.Zero,Quaternion.Identity);}
    public Vector3 Measure(Vector3 hip,Vector3 lo,Vector3 hi){
        var top=new Vector3((lo.X+hi.X)*.5f,hi.Y,(lo.Z+hi.Z)*.5f);
        if(!float.IsFinite(hip.LengthSquared())||!float.IsFinite(top.LengthSquared()))throw new ArgumentException("Invalid hip or garment coordinates");
        RawDistance=Vector3.Distance(hip,top);
        if(ReferenceHip is not Vector3 reference){
            if(RawDistance>.4f)throw new ArgumentException($"Stand still to calibrate: hip/top distance {RawDistance:F3} m");
            return Vector3.Zero;
        }
        var delta=hip-reference;
        if(delta.Length()>.75f)throw new ArgumentException($"Hip animation offset outside calibrated range: {delta.Length():F3} m");
        return delta;
    }
    // Rigid reference-pelvis pose: x' = hip + R * (x - referenceHip).
    // Initial standing alignment is still mandatory. A 1.25m translation bound
    // permits larger posture transitions but rejects unrelated coordinate frames.
    public RigidFrame MeasureRigid(Vector3 hip,Quaternion orientation,Vector3 lo,Vector3 hi){
        var top=new Vector3((lo.X+hi.X)*.5f,hi.Y,(lo.Z+hi.Z)*.5f);
        float norm=orientation.LengthSquared();
        if(!float.IsFinite(hip.LengthSquared())||!float.IsFinite(top.LengthSquared())||!float.IsFinite(norm)||norm<.98f||norm>1.02f)
            throw new ArgumentException("Invalid pelvis rigid transform");
        RawDistance=Vector3.Distance(hip,top);
        if(ReferenceHip is not Vector3 reference||ReferenceRotation is not Quaternion refRotation){
            AttemptedDelta=0;
            if(RawDistance>.4f)throw new ArgumentException($"Stand still to calibrate: hip/top distance {RawDistance:F3} m");
            return new(Vector3.Zero,Quaternion.Identity);
        }
        AttemptedDelta=Vector3.Distance(hip,reference);
        if(AttemptedDelta>1.25f)throw new ArgumentException($"Hip posture displacement outside rigid range: {AttemptedDelta:F3} m");
        var q=Quaternion.Normalize(orientation*Quaternion.Conjugate(refRotation));
        return new(hip-Vector3.Transform(reference,q),q);
    }
    public void AcceptRigid(Vector3 hip,Quaternion orientation,RigidFrame frame){
        ReferenceHip??=hip;ReferenceRotation??=Quaternion.Normalize(orientation);
        Delta=hip-ReferenceHip.Value;Frame=frame;
    }
    // Call only after the complete candidate pose passed the segment checks.
    public void Accept(Vector3 hip,Vector3 delta){ReferenceHip??=hip;Delta=delta;}
}
