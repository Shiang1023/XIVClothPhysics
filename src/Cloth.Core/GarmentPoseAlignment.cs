using System.Numerics;
namespace XIVClothPhysics;

// Explicit standing-pose calibration. Translates the garment frame with model-space hip motion.
// Not a full skeleton skinning transform; no rotation/scale fitting.
public sealed class GarmentPoseAlignment {
    public Vector3? ReferenceHip {get;private set;}
    public Vector3 Delta {get;private set;}
    public float RawDistance {get;private set;}
    public void Clear(){ReferenceHip=null;Delta=Vector3.Zero;RawDistance=0;}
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
    // Call only after the complete candidate pose passed the segment checks.
    public void Accept(Vector3 hip,Vector3 delta){ReferenceHip??=hip;Delta=delta;}
}
