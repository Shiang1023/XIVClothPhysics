using System.Numerics;
using XIVClothPhysics;
const float dt=1f/120;
foreach(var pose in new[]{"stand","run","jump","lie","side"}){
    var cloth=new Cloth();var s=new ClothSettings();Vector3 o=Vector3.Zero;
    Quaternion q=pose=="lie"?Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI/2):pose=="side"?Quaternion.CreateFromAxisAngle(Vector3.UnitZ,MathF.PI/2):Quaternion.Identity;
    cloth.Reset(o,q);
    for(int i=0;i<240;i++){
        float t=i*dt;
        o=pose=="run"?new Vector3(.025f*MathF.Sin(t*9),.026f*MathF.Sin(t*18),.055f*MathF.Sin(t*9)):pose=="jump"?new Vector3(0,.28f*MathF.Max(0,MathF.Sin(t*MathF.PI/.75f)),0):Vector3.Zero;
        cloth.Step(dt,s,o,q);
        if(!cloth.IsFinite())throw new Exception(pose+": nonfinite");
        for(int j=0;j<cloth.P.Length;j++)if(cloth.W[j]==0&&Vector3.Distance(cloth.P[j],Cloth.World(cloth.Rest[j],o,q))>1e-6f)throw new Exception(pose+": anchor drift");
        if(cloth.P.Any(p=>Vector3.Distance(p,o)>2))throw new Exception(pose+": unstable displacement");
    }
    Console.WriteLine($"PASS {pose}: {cloth.P.Length} nodes, {cloth.Edges.Count} constraints");
}
var test=new ClothSettings{Gravity=float.NaN,Iterations=1000,Stretch=-1};test.Sanitize();
if(test.Gravity!=9.8f||test.Iterations!=15||test.Stretch!=0)throw new Exception("Sanitization failed");
Console.WriteLine("PASS parameter sanitization");

var cap=new BodyCapsule(Vector3.Zero,Vector3.UnitY,.1f);
var projected=cap.Project(new Vector3(0,.5f,0),.003f,out bool contact);
if(!contact||MathF.Abs(new Vector2(projected.X,projected.Z).Length()-.103f)>1e-5f)throw new Exception("capsule axis contact");
var outside=new Vector3(.3f,.5f,0);
if(cap.Project(outside,.003f,out contact)!=outside||contact)throw new Exception("capsule outside");
var sphere=new BodyCapsule(Vector3.Zero,Vector3.Zero,.1f);
if(MathF.Abs(sphere.Project(Vector3.Zero,0,out contact).Length()-.1f)>1e-5f||!contact)throw new Exception("sphere center");
Console.WriteLine("PASS capsule projection");
foreach(float angle in new[]{0f,MathF.PI/2,-MathF.PI/2}){
    var q0=Quaternion.CreateFromAxisAngle(Vector3.UnitX,angle);
    Vector3 R(Vector3 v)=>Vector3.Transform(v,q0);
    if(!BodyPose.TryFrame(R(Vector3.Zero),R(new(0,.35f,0)),R(new(.12f,.28f,0)),R(new(-.12f,.28f,0)),out var center,out var frame))throw new Exception("body frame");
    if(Vector3.Distance(Vector3.Transform(Vector3.UnitY,frame),R(Vector3.UnitY))>1e-5f)throw new Exception("frame direction");
    var c=new Cloth();var settings=new ClothSettings();c.Reset(center,frame);
    for(int i=0;i<120;i++){
        Vector3 offset=new(.025f*MathF.Sin(i*dt*6),0,0);
        var colliders=new[]{new BodyCapsule(R(Vector3.Zero)+offset,R(new(0,.35f,0))+offset,.105f)};
        c.Step(dt,settings,center+offset,frame,colliders);
        if(!c.IsFinite()||c.P.Any(p=>Vector3.Distance(p,center+offset)>2))throw new Exception("dynamic body instability");
    }
}
if(BodyPose.TryFrame(Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.Zero,out _,out _))throw new Exception("degenerate pose accepted");
Console.WriteLine("PASS standing and horizontal body frame + moving capsule smoke tests");
