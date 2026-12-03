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
