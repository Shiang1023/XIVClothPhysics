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

var raw=new byte[64];
void FloatAt(int offset,float value)=>System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(offset,4),value);
FloatAt(4,1);FloatAt(8,2);FloatAt(12,3);FloatAt(24,-1);FloatAt(28,5);FloatAt(32,6);
var points=MeshGeometry.DecodePositions(raw,0,20,4,2,2);
if(points[0]!=new Vector3(1,2,3)||points[1]!=new Vector3(-1,5,6))throw new Exception("mesh stride/offset");
var half=new byte[8];System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(half.AsSpan(0,2),BitConverter.HalfToUInt16Bits((Half)1.5f));
if(MeshGeometry.DecodePositions(half,0,8,0,1,14)[0].X!=1.5f)throw new Exception("half position");
if(!MeshGeometry.DecodeIndices(new byte[]{0,0,1,0,2,0},0,3,3).SequenceEqual(new[]{0,1,2}))throw new Exception("indices");
void Reject(Action a){try{a();}catch(ArgumentException){return;}throw new Exception("invalid mesh accepted");}
Reject(()=>MeshGeometry.DecodePositions(raw,0,8,4,2,2));Reject(()=>MeshGeometry.DecodePositions(raw,60,20,4,2,2));Reject(()=>MeshGeometry.DecodeIndices(new byte[]{0,0,1,0,3,0},0,3,3));
if(MeshGeometry.Deform(new(0,1,0),0,1,.2f,2,0)!=new Vector3(0,1,0)||Vector3.Distance(MeshGeometry.Deform(Vector3.Zero,0,1,.2f,2,0),new(0,.2f,0))>1e-6f)throw new Exception("anchor/lift");
Console.WriteLine("PASS mesh positions (stride, offset, half), indices, bounds, deformation");

var request="chara/equipment/e6119/model/c1401e6119_dwn.mdl";
var alternatives=EquipmentMeshCandidates.Enumerate(request);
if(alternatives[0]!=request||alternatives[1]!="chara/equipment/e6119/model/c0201e6119_dwn.mdl"||alternatives.Distinct().Count()!=alternatives.Length||alternatives.Length!=18)throw new Exception("equipment candidates");
Reject(()=>EquipmentMeshCandidates.Enumerate("chara/equipment/e6119/model/c1401e1234_dwn.mdl"));
Console.WriteLine("PASS equipment candidate enumeration and matching IDs");

var fakeMdl=new byte[68+136+512];
fakeMdl[204]=1;fakeMdl[208]=20;fakeMdl[212]=65;
var metadata=MeshResourceEvidence.FilePrefix(fakeMdl,1);
if(metadata.Length!=256||metadata[8]!=65||MeshResourceEvidence.MatchingBytes(metadata,metadata)!=256)throw new Exception("metadata prefix");
var changed=(byte[])metadata.Clone();changed[8]=66;
if(MeshResourceEvidence.MatchingBytes(metadata,changed)!=255)throw new Exception("metadata diff");
Reject(()=>MeshResourceEvidence.FilePrefix(new byte[128],1));
Reject(()=>MeshResourceEvidence.DecodeName(new byte[]{65,0,66}));
if(!MeshResourceEvidence.IsVanillaEquipmentPath("chara/equipment/e6119/model/c0201e6119_dwn.mdl")||
    MeshResourceEvidence.IsVanillaEquipmentPath("chara/equipment/e6119/model/c0201e1234_dwn.mdl")||
    MeshResourceEvidence.IsVanillaEquipmentPath("C:/test.mdl"))throw new Exception("resource path validation");
Console.WriteLine("PASS metadata prefix and resource name validation");

if(MeshClassification.Suggest("/mt_c0201b0001_a.mtrl")!=MeshRole.Body||
   MeshClassification.Suggest("mt_c1401b0001_bibo.mtrl")!=MeshRole.Body||
   MeshClassification.Suggest("mt_c0201e6119_dwn_a.mtrl")!=MeshRole.EquipmentCandidate||
   MeshClassification.Suggest("mt_e6208_top_b.mtrl")!=MeshRole.EquipmentCandidate||
   MeshClassification.Suggest("custom.mtrl")!=MeshRole.Unknown)throw new Exception("material classification");
if(MeshClassification.ReadString(new byte[]{65,0,66,0},2)!="B"||MeshClassification.ReadString(new byte[]{65},0)!="")throw new Exception("material string bounds");
var restPoint=new Vector3(.1f,.1f,.1f);
foreach(var role in Enum.GetValues<MeshRole>()){
    var actual=MeshClassification.Preview(restPoint,role,true,0,1,.2f,.2f,2,0);
    if(role!=MeshRole.Cloth&&actual!=restPoint)throw new Exception("protected role moved");
}
if(MeshClassification.Preview(restPoint,MeshRole.Cloth,false,0,1,.2f,.2f,2,0)!=restPoint||
   MeshClassification.Preview(new(0,.9f,0),MeshRole.Cloth,true,0,1,.2f,.2f,2,0)!=new Vector3(0,.9f,0)||
   MathF.Abs(MeshClassification.Preview(Vector3.Zero,MeshRole.Cloth,true,0,1,.2f,.2f,2,0).Y-.2f)>1e-6f||
   MeshClassification.Weight(1,1,1,.2f)!=0)throw new Exception("anchor or disabled mesh");
Console.WriteLine("PASS mesh classification, protected roles, explicit enable and per-mesh anchor mask");

var draws=new[]{new DrawCandidate(0,0,-1,0,0,1842,0),new DrawCandidate(0,1,-1,1,1842,1080,1842),new DrawCandidate(1,2,-1,0,0,1080,0)};
if(DrawCorrelation.Match(draws,1080,null).Length!=2||DrawCorrelation.Match(draws,1080,1842).Single().Mesh!=1||
   DrawCorrelation.Match(draws,1080,0,0).Single().Mesh!=1||DrawCorrelation.Match(draws,1,null).Length!=0||
   !DrawCorrelation.ValidRange(10,12,13,6)||DrawCorrelation.ValidRange(10,12,9,6)||DrawCorrelation.ValidRange(uint.MaxValue,3,0,3))
    throw new Exception("draw correlation");
if(DrawCorrelation.IndexFingerprint(new byte[]{0,1})==DrawCorrelation.IndexFingerprint(new byte[]{1,0}))throw new Exception("index fingerprint");
Console.WriteLine("PASS draw range validation, ambiguous/relative/absolute candidates and file index fingerprint");

var vertexEvidence=new byte[80];for(int i=0;i<vertexEvidence.Length;i++)vertexEvidence[i]=(byte)i;
var evidenceIndices=new byte[]{2,0,0,0,2,0};
var expectedPositionBytes=vertexEvidence.AsSpan(42,12).ToArray().Concat(vertexEvidence.AsSpan(2,12).ToArray()).Concat(vertexEvidence.AsSpan(42,12).ToArray()).ToArray();
if(IndexedPositionEvidence.Fingerprint(vertexEvidence,evidenceIndices,0,20,2,2,3)!=DrawCorrelation.IndexFingerprint(expectedPositionBytes))throw new Exception("indexed position evidence");
Reject(()=>IndexedPositionEvidence.Fingerprint(vertexEvidence,new byte[]{3,0},0,20,2,2,3));
Reject(()=>IndexedPositionEvidence.Fingerprint(vertexEvidence,evidenceIndices,0,20,10,2,3));
Console.WriteLine("PASS indexed position fingerprint and range checks");

var liftRaw=new byte[100];for(int i=0;i<liftRaw.Length;i++)liftRaw[i]=0xA5;
void LiftF(int o,float v)=>System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(liftRaw.AsSpan(o,4),v);
void LiftH(int o,float v)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(liftRaw.AsSpan(o,2),BitConverter.HalfToUInt16Bits((Half)v));
for(int i=0;i<2;i++){LiftF(i*20,0);LiftF(i*20+4,i);LiftF(i*20+8,0);LiftH(40+i*16,0);LiftH(42+i*16,i);LiftH(44+i*16,0);}LiftH(72,0);LiftH(74,2);LiftH(76,0);
var lift=StaticMeshLift.Apply(liftRaw,new[]{new LiftStream(0,20,0,2,2),new LiftStream(40,16,0,2,14)},.1f,.2f);
if(lift.Changed!=2||!lift.Data.AsSpan(20,20).SequenceEqual(liftRaw.AsSpan(20,20))||!lift.Data.AsSpan(56).SequenceEqual(liftRaw.AsSpan(56))||
   MathF.Abs(MeshGeometry.DecodePositions(lift.Data,0,20,0,2,2)[0].Y-.1f)>1e-6f||
   MathF.Abs(MeshGeometry.DecodePositions(lift.Data,40,16,0,2,14)[0].Y-.1f)>.001f)throw new Exception("static lift audit");
if(StaticMeshLift.ValidDisjoint(new[]{new FileStreamRange(0,30),new FileStreamRange(20,10)},100))throw new Exception("overlap accepted");
Reject(()=>StaticMeshLift.Apply(liftRaw,new[]{new LiftStream(0,20,0,2,2),new LiftStream(20,20,0,2,2)},.1f,.2f));
Console.WriteLine("PASS static lift float3/half4, protected bytes and overlap guards");

var islandPoints=new Vector3[]{new(0,0,0),new(1,0,0),new(0,1,0),new(0,0,0),new(-1,0,0),new(-1,1,0),new(3,0,0),new(4,0,0),new(3,1,0),new(9,9,9)};
int[] islandIndices=[0,1,2,3,4,5,6,7,8];
var islands=MeshIslands.Build(islandPoints,islandIndices);
if(islands.Length!=2||MeshIslands.Build(islandPoints,islandIndices,false).Length!=3||islands[0].Vertices.Length!=6||islands[1].Vertices.Length!=3)throw new Exception("island connectivity or seam welding");
var mask=MeshIslands.Mask(islandPoints.Length,islands,new[]{1});
if(mask.Count(x=>x)!=3||mask[0]||mask[9]||!mask[6])throw new Exception("island mask");
Reject(()=>MeshIslands.Build(islandPoints,new[]{0,1,10}));
var masked=StaticMeshLift.Apply(liftRaw,new[]{new LiftStream(40,16,0,3,14,new[]{true,true,false})},.1f,.2f);
if(masked.Changed!=1||!masked.Data.AsSpan(0,42).SequenceEqual(liftRaw.AsSpan(0,42))||!masked.Data.AsSpan(44).SequenceEqual(liftRaw.AsSpan(44)))throw new Exception("masked lift changed protected bytes");
Reject(()=>StaticMeshLift.Apply(liftRaw,new[]{new LiftStream(40,16,0,3,14,new[]{false,false,false})},.1f,.2f));
Reject(()=>StaticMeshLift.Apply(liftRaw,new[]{new LiftStream(0,20,0,2,2,new[]{true})},.1f,.2f));
Console.WriteLine("PASS deterministic islands, exact seam weld, unreferenced protection and masked float/half lift");

var triPoints=new Vector3[]{new(0,0,0),new(1,0,0),new(0,1,0),new(1,1,0),new(2,1,0)};
int[] triIndices=[0,1,2,2,1,3,3,1,4];
var adjacency=TriangleRegions.BuildAdjacency(triIndices);
var normals=TriangleRegions.FaceNormals(triPoints,triIndices);
var selectedFaces=new[]{true,false,false};
var grown=TriangleRegions.GrowOneRing(selectedFaces,adjacency,normals,35);
if(!grown.SequenceEqual(new[]{true,true,false}))throw new Exception("one-ring smooth face expansion");
var vertexMask=TriangleRegions.BuildInteriorVertexMask(5,triIndices,selectedFaces);
if(!vertexMask.SequenceEqual(new[]{true,false,false,false,false}))throw new Exception("shared boundary vertices must stay fixed");
var screen=new[]{new Vector2(0,0),new Vector2(10,0),new Vector2(0,10),new Vector2(0,0),new Vector2(10,0),new Vector2(0,10)};
var depth=new[]{0f,0f,0f,1f,1f,1f};
int hit=TriangleRegions.HitTest(screen,depth,new[]{0,1,2,3,4,5},new Vector2(4,4));
if(hit!=1)throw new Exception("frontmost triangle picking");
Console.WriteLine("PASS face adjacency, one-ring growth, shared-boundary protection and frontmost triangle picking");

using(var archiveStream=new MemoryStream()){
    using(var archiveZip=new System.IO.Compression.ZipArchive(archiveStream,System.IO.Compression.ZipArchiveMode.Create,true)){
        void AddZip(string name,string content,bool bom=false){using var writer=new StreamWriter(archiveZip.CreateEntry(name).Open(),new System.Text.UTF8Encoding(bom));writer.Write(content);}
        AddZip("default_mod.json","{\"Files\":{}}",true);
        AddZip("group_001_options.json","{\"Name\":\"Bottom\",\"Options\":[{\"Name\":\"Original\",\"Files\":{}},{\"Name\":\"Test\",\"Files\":{\"chara/equipment/e1234/model/c0201e1234_dwn.mdl\":\"files\\\\skirt.mdl\"}}]}",true);
        AddZip("group_002_plain.json","{\"Name\":\"Plain\",\"Options\":[{\"Name\":\"Test plain\",\"Files\":{\"chara/equipment/e1234/model/c0201e1234_dwn.mdl\":\"files/skirt.mdl\"}}]}");
        AddZip("files/skirt.mdl","not a model");
    }
    archiveStream.Position=0;
    using var zip=new System.IO.Compression.ZipArchive(archiveStream,System.IO.Compression.ZipArchiveMode.Read);
    var choices=LocalModelArchive.Scan(zip);
    if(choices.Length!=2||choices[0].Option!="Test"||choices[0].Entry!="files/skirt.mdl"||choices[1].Option!="Test plain")throw new Exception("PMP option discovery");
    Reject(()=>LocalModelArchive.ReadModel(zip,choices[0]));
}
var rawWeights=new byte[]{255,0,0,0,0,1,0,0,128,127,0,0,0,1,0,0};
var influence=VertexWeightEvidence.Summarize(rawWeights,2,0,8,4,8,2);
if(influence[0].Count!=2||influence[1].Count!=1||Math.Abs(influence[0].Weight+influence[1].Weight-2)>1e-9)throw new Exception("blend weight evidence");
Reject(()=>VertexWeightEvidence.Summarize(rawWeights,2,0,8,4,8,1));
Reject(()=>LocalModelArchive.Preflight(new byte[68]));
Console.WriteLine("PASS local PMP option mappings (UTF-8 with and without BOM), MDL preflight and normalized blend weight evidence");

var v6Fixture=new byte[32];
void Put16(byte[] b,int o,ushort v)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o,2),v);
void Put32(byte[] b,int o,uint v)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o,4),v);
// Two palettes; second offset relative to its own entry, non-contiguous data.
Put16(v6Fixture,0,3);Put16(v6Fixture,2,3);Put16(v6Fixture,4,5);Put16(v6Fixture,6,2);
Put16(v6Fixture,12,1);Put16(v6Fixture,14,3);Put16(v6Fixture,16,5);Put16(v6Fixture,24,0);Put16(v6Fixture,26,2);
var v6Palettes=LocalMdlMetadata.ReadPalettes(v6Fixture,2,6,true);
if(!v6Palettes[0].SequenceEqual(new ushort[]{1,3,5})||!v6Palettes[1].SequenceEqual(new ushort[]{0,2}))throw new Exception("v6 relative palettes");
var badPalette=(byte[])v6Fixture.Clone();Put16(badPalette,4,99);Reject(()=>LocalMdlMetadata.ReadPalettes(badPalette,2,6,true));
badPalette=(byte[])v6Fixture.Clone();Put16(badPalette,12,6);Reject(()=>LocalMdlMetadata.ReadPalettes(badPalette,2,6,true));
var v5Fixture=new byte[132];Put16(v5Fixture,0,3);Put16(v5Fixture,2,2);Put32(v5Fixture,128,2);
if(!LocalMdlMetadata.ReadPalettes(v5Fixture,1,6,false)[0].SequenceEqual(new ushort[]{3,2}))throw new Exception("v5 palette");
var mdlFixture=new byte[800];Put32(mdlFixture,0,0x01000006);Put16(mdlFixture,12,1);Put16(mdlFixture,14,1);
Put32(mdlFixture,16,700);Put32(mdlFixture,28,760);Put32(mdlFixture,40,60);Put32(mdlFixture,52,6);mdlFixture[64]=1;mdlFixture[76]=255;
// Header at 212, 1 mesh, 1 material, 6 bone names, 2 bone tables; 12-byte palette data + 8-byte directory.
Put16(mdlFixture,216,1);Put16(mdlFixture,222,1);Put16(mdlFixture,224,6);Put16(mdlFixture,226,2);Put16(mdlFixture,256,6);
var localLayout=LocalMdlMetadata.Locate(mdlFixture);
if(localLayout.Header!=212||localLayout.BoneStart!=512||localLayout.BoneEnd!=532)throw new Exception("v6 metadata layout");
Put16(mdlFixture,256,400);Reject(()=>LocalMdlMetadata.Locate(mdlFixture));
Console.WriteLine("PASS v5/v6 bone palette layout, relative offsets, metadata bounds and invalid index guards");

// Two connected quads with duplicate seam vertices, plus a disconnected unanchored triangle.
// Entire source geometry is synthetic and may be freely distributed.
Vector3[] garmentPoints=[new(-.1f,.3f,0),new(0,.3f,0),new(-.1f,.15f,0),new(0,.15f,0),
    new(0,.3f,0),new(.1f,.3f,0),new(0,.15f,0),new(.1f,.15f,0),
    new(-.1f,0,0),new(0,0,0),new(.1f,0,0),new(.3f,0,0),new(.4f,0,0),new(.3f,.05f,0)];
int[] garmentIndices=[0,2,1,1,2,3,4,6,5,5,6,7,2,8,3,3,8,9,6,9,7,7,9,10,11,12,13];
var garmentOriginal=(Vector3[])garmentPoints.Clone();
var garmentMask=Enumerable.Repeat(true,garmentPoints.Length).ToArray();
var garmentTest=new GarmentXpbd(garmentPoints,garmentIndices,garmentMask,.2f);
if(garmentTest.P.Length!=12||garmentTest.VertexToNode[1]!=garmentTest.VertexToNode[4]||garmentTest.OrphanComponents!=1||!garmentTest.IsPinned(11)||
   garmentTest.StretchCount==0||garmentTest.BendCount==0||!garmentTest.IsPinned(0)||garmentTest.IsPinned(8))throw new Exception("garment topology/anchors");
var garmentZero=new ClothSettings{Gravity=0,Body=false,Self=false};
for(int k=0;k<120;k++)garmentTest.Step(dt,garmentZero,Vector3.Zero,Quaternion.Identity);
if(garmentTest.MaxDisplacement>1e-5f)throw new Exception("zero-gravity garment drift");
var garmentSettingsTest=new ClothSettings{Body=false,Self=false,Stretch=.9f,Bend=.4f};
float maxGarmentMotion=0;
for(int k=0;k<480;k++){
    float time=k*dt;var root=new Vector3(.05f*MathF.Sin(time*5),.015f*MathF.Sin(time*10),0);
    var turn=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.2f*MathF.Sin(time*3));
    garmentTest.Step(dt,garmentSettingsTest,root,turn);
    maxGarmentMotion=Math.Max(maxGarmentMotion,garmentTest.MaxDisplacement);
    if(garmentTest.MaxStretchRatio>1.5f)throw new Exception("garment edge stretch");
    for(int j=0;j<garmentPoints.Length;j++)if(garmentTest.IsPinned(j)&&Vector3.Distance(garmentTest.LocalVertex(j),garmentPoints[j])>1e-5f)throw new Exception("garment pin drift");
    if(Vector3.Distance(garmentTest.LocalVertex(3),garmentTest.LocalVertex(6))>1e-6f)throw new Exception("welded seam split");
}
if(maxGarmentMotion<.001f||!garmentPoints.SequenceEqual(garmentOriginal))throw new Exception("garment deformation or input mutation");
garmentMask[6]=false;var protectedGarment=new GarmentXpbd(garmentPoints,garmentIndices,garmentMask,.2f);
if(!protectedGarment.IsPinned(3)||!protectedGarment.IsPinned(6))throw new Exception("protected seam must win");
Reject(()=>new GarmentXpbd(garmentPoints,garmentIndices,new bool[garmentPoints.Length],.2f));
Reject(()=>new GarmentXpbd(garmentPoints,new[]{0,1,999},garmentMask,.2f));
Console.WriteLine($"PASS indexed garment XPBD: seam mapping, pins, protected disconnected components, zero gravity, moving root and bounded stretch ({maxGarmentMotion:F3} m)");

var contactP=new Vector3[]{new(0,0,0),new(.001f,0,0),new(.001f,0,0)};
var contactRest=new Vector3[]{new(-.1f,0,0),new(.1f,0,0),new(.2f,0,0)};
var contactSolver=new GarmentContacts(new[]{(0,2),(1,2)});
if(contactSolver.SelfProject(contactP,contactRest,new[]{0f,1f,0f},.004f)!=1||MathF.Abs(contactP[1].X-.004f)>1e-6f||contactP[0]!=Vector3.Zero||contactP[2].X!=.001f)throw new Exception("self collision or protected neighbor");
var contactFriction=GarmentContacts.Friction(new Vector3(1,-1,0),Vector3.UnitY,.5f);
if(Vector3.Distance(contactFriction,new Vector3(.5f,0,0))>1e-6f)throw new Exception("contact friction");
var testProxy=GarmentLegProxy.Synthetic(new(-.2f,0,-.1f),new(.2f,.3f,.1f),.2f,.07f,.05f,.08f,0);
if(testProxy.Length!=5||testProxy.Any(c=>c.Radius<=0))throw new Exception("synthetic leg proxy");
var boneProxy=GarmentLegProxy.FromBones(new(-.08f,.3f,0),new(.08f,.3f,0),new(-.08f,0,0),new(.08f,0,0),new(-.08f,-.3f,0),new(.08f,-.3f,0),new(-.2f,0,-.1f),new(.2f,.3f,.1f),.07f,.05f,.08f,0);
if(boneProxy.Length!=5)throw new Exception("bone capsule layout");
Reject(()=>GarmentLegProxy.FromBones(Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.One,.07f,.05f,.08f,0));
var collisionMask=Enumerable.Repeat(true,garmentPoints.Length).ToArray();
var collisionGarment=new GarmentXpbd(garmentPoints,garmentIndices,collisionMask,.2f);
var collisionSettings=new ClothSettings{Gravity=0,Body=true,Self=true,Stretch=.8f,Bend=.4f,Iterations=10};
int projectedContacts=0;
for(int k=0;k<120;k++){
    var movingCap=new BodyCapsule(new(-.1f,.03f,.02f+.004f*MathF.Sin(k*dt*5)),new(.1f,.03f,.02f+.004f*MathF.Sin(k*dt*5)),.035f);
    collisionGarment.Step(dt,collisionSettings,Vector3.Zero,Quaternion.Identity,new[]{movingCap},.15f,.004f);
    projectedContacts+=collisionGarment.BodyContacts;
    if(collisionGarment.MaxBodyPenetration>1e-5f||collisionGarment.MaxStretchRatio>2)throw new Exception("capsule residual or unstable stretch");
    for(int j=0;j<garmentPoints.Length;j++)if(collisionGarment.IsPinned(j)&&Vector3.Distance(collisionGarment.LocalVertex(j),garmentPoints[j])>1e-6f)throw new Exception("contact changed fixed vertex");
}
if(projectedContacts==0)throw new Exception("no body projections observed");
Console.WriteLine("PASS garment moving capsule contacts, residual, pin protection, self-contact exclusions and approximate friction");

var doubleKneeProxy=GarmentLegProxy.FromDoubleKnees(
    new(-.08f,.65f,0),new(.08f,.65f,0),
    new(-.08f,.32f,0),new(.08f,.32f,0),
    new(-.08f,.28f,0),new(.08f,.28f,0),
    new(-.08f,0,0),new(.08f,0,0),
    new(-.2f,.35f,-.1f),new(.2f,.70f,.1f),.07f,.05f,.08f,0);
if(doubleKneeProxy.Length!=5||Vector3.Distance(doubleKneeProxy[1].B,new(-.08f,.30f,0))>1e-6f||
   Vector3.Distance(doubleKneeProxy[3].B,new(-.08f,0,0))>1e-6f)throw new Exception("double knee proxy endpoints");
Reject(()=>GarmentLegProxy.FromDoubleKnees(
    new(-.08f,.65f,0),new(.08f,.65f,0),
    new(-.08f,.32f,0),new(.08f,.32f,0),
    new(-.08f,.28f,0),new(.08f,.28f,0),
    new(-.08f,.27f,0),new(.08f,.27f,0),
    new(-.2f,.35f,-.1f),new(.2f,.70f,.1f),.07f,.05f,.08f,0));
Console.WriteLine("PASS double-knee mapping with short b-c segment, actual d endpoint and invalid calf guard");

// Standing calibration must survive ordinary model-space vertical hip motion,
// while rejecting an unrelated frame or an invalid initial alignment.
var pelvisAlign=new GarmentPoseAlignment();
var alignLo=new Vector3(-.2f,.35f,-.1f);var alignHi=new Vector3(.2f,.7f,.1f);
var standingHip=new Vector3(0,.65f,0);
var alignZero=pelvisAlign.Measure(standingHip,alignLo,alignHi);
if(alignZero!=Vector3.Zero||pelvisAlign.ReferenceHip.HasValue)throw new Exception("premature pelvis calibration");
pelvisAlign.Accept(standingHip,alignZero);
var jumpingHip=standingHip+new Vector3(0,.5f,0);
var alignDelta=pelvisAlign.Measure(jumpingHip,alignLo,alignHi);
if(MathF.Abs(alignDelta.Y-.5f)>1e-6f||pelvisAlign.RawDistance<=.4f)throw new Exception("animated hip translation not separated");
var shiftedProxy=GarmentLegProxy.FromDoubleKnees(
    new Vector3(-.08f,1.15f,0)-alignDelta,new Vector3(.08f,1.15f,0)-alignDelta,
    new Vector3(-.08f,.82f,0)-alignDelta,new Vector3(.08f,.82f,0)-alignDelta,
    new Vector3(-.08f,.78f,0)-alignDelta,new Vector3(.08f,.78f,0)-alignDelta,
    new Vector3(-.08f,.5f,0)-alignDelta,new Vector3(.08f,.5f,0)-alignDelta,
    alignLo,alignHi,.07f,.05f,.08f,0);
if(Vector3.Distance(shiftedProxy[1].A+alignDelta,new Vector3(-.08f,1.15f,0))>1e-6f)throw new Exception("calibrated capsule world position changed");
pelvisAlign.Accept(jumpingHip,alignDelta);
Reject(()=>pelvisAlign.Measure(standingHip+Vector3.UnitY,alignLo,alignHi));
if(pelvisAlign.Delta!=alignDelta||pelvisAlign.ReferenceHip!=standingHip)throw new Exception("rejected pose modified accepted alignment");
pelvisAlign.Clear();Reject(()=>pelvisAlign.Measure(jumpingHip,alignLo,alignHi));
if(pelvisAlign.ReferenceHip.HasValue)throw new Exception("failed calibration accepted");
Console.WriteLine("PASS pelvis-relative alignment, jump translation, preserved world capsule positions and invalid pose guard");

var rigidAlignment=new GarmentPoseAlignment();
var rigidLo=new Vector3(-.2f,.35f,-.1f);var rigidHi=new Vector3(.2f,.7f,.1f);
var rigidHip=new Vector3(0,.65f,0);
var rigidStand=rigidAlignment.MeasureRigid(rigidHip,Quaternion.Identity,rigidLo,rigidHi);
rigidAlignment.AcceptRigid(rigidHip,Quaternion.Identity,rigidStand);
var rigidLyingHip=new Vector3(0,.05f,.65f);
var rigidTurn=Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI/2);
var rigidPose=rigidAlignment.MeasureRigid(rigidLyingHip,rigidTurn,rigidLo,rigidHi);
if(Vector3.Distance(rigidPose.Apply(rigidHip),rigidLyingHip)>1e-5f||
   Vector3.Distance(rigidPose.Unpose(rigidLyingHip),rigidHip)>1e-5f||
   rigidAlignment.AttemptedDelta<.75f)throw new Exception("rigid pelvis pivot / lying transition");
Vector3[] rigidRest=[new(-.08f,.65f,0),new(.08f,.65f,0),new(-.08f,.32f,0),new(.08f,.32f,0),
    new(-.08f,.28f,0),new(.08f,.28f,0),new(-.08f,0,0),new(.08f,0,0)];
var rigidUnposed=rigidRest.Select(v=>rigidPose.Unpose(rigidPose.Apply(v))).ToArray();
var rigidCaps=GarmentLegProxy.FromDoubleKnees(rigidUnposed[0],rigidUnposed[1],rigidUnposed[2],rigidUnposed[3],rigidUnposed[4],rigidUnposed[5],rigidUnposed[6],rigidUnposed[7],rigidLo,rigidHi,.07f,.05f,.08f,0);
var rigidRoot=new Vector3(.1f,0,.2f);var rigidYaw=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.4f);
var rigidOrigin=rigidRoot+Vector3.Transform(rigidPose.Translation,rigidYaw);
var rigidQ=Quaternion.Normalize(rigidYaw*rigidPose.Rotation);
if(Vector3.Distance(Cloth.World(rigidCaps[3].B,rigidOrigin,rigidQ),Cloth.World(rigidPose.Apply(rigidRest[6]),rigidRoot,rigidYaw))>1e-5f)
    throw new Exception("rigid pelvis composed world capsule");
rigidAlignment.AcceptRigid(rigidLyingHip,rigidTurn,rigidPose);
Reject(()=>rigidAlignment.MeasureRigid(rigidHip+new Vector3(0,2,0),rigidTurn,rigidLo,rigidHi));
if(rigidAlignment.Frame!=rigidPose)throw new Exception("rejected rigid frame changed accepted pose");
rigidAlignment.Clear();Reject(()=>rigidAlignment.MeasureRigid(rigidLyingHip,rigidTurn,rigidLo,rigidHi));
Console.WriteLine("PASS rigid pelvis pivot, 90-degree lying pose, world capsule composition and rejected-frame protection");

var ordinaryActor=new GarmentActorKey(0,1,(nint)100);
var gposeActor=new GarmentActorKey(201,2,(nint)200);
var replacedActor=new GarmentActorKey(201,3,(nint)200);
if(GarmentActorSelection.Resolve(false,ordinaryActor,null,null)!=ordinaryActor||
   GarmentActorSelection.Resolve(true,ordinaryActor,null,null)!=null||
   GarmentActorSelection.Resolve(true,ordinaryActor,gposeActor,gposeActor)!=gposeActor||
   GarmentActorSelection.Resolve(true,ordinaryActor,gposeActor,replacedActor)!=null||
   GarmentActorSelection.Resolve(true,ordinaryActor,gposeActor,null)!=null||
   GarmentActorSelection.Resolve(true,ordinaryActor,ordinaryActor,ordinaryActor)!=null||
   GarmentActorSelection.IsGposeCandidate(200)||!GarmentActorSelection.IsGposeCandidate(439)||GarmentActorSelection.IsGposeCandidate(440))
    throw new Exception("GPose explicit actor routing or identity");
Console.WriteLine("PASS explicit GPose actor routing, no local fallback and actor replacement guard");

var stab=new GarmentStability();
var stabOld=Vector3.Zero;var stabNew=new Vector3(0,.5f,0);
var stabQ=Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI/2);
var stabPoint=new Vector3(0,-.3f,0);
var stabCarry=stab.Carry(stabPoint,stabOld,stabNew,stabQ,1,dt);
var stabFullyCarried=Cloth.World(stabPoint,stabNew,stabQ);
if(Vector3.Distance(stabCarry,stabFullyCarried)>stab.MaxLagSpeed*dt+1e-6f)throw new Exception("bounded animation inertia");
if(!GarmentStability.IsStandingReference(new(0,.7f,0),new(0,1.2f,0),new(-.1f,0,0),new(.1f,0,0))||
   GarmentStability.IsStandingReference(new(0,.7f,0),new(0,.7f,.5f),new(-.1f,.7f,-.6f),new(.1f,.7f,-.6f)))throw new Exception("GPose upright reference guard");
var stableGarment=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var stableSettings=new ClothSettings{Body=false,Self=false,Gravity=9.8f,Stretch=.95f,Bend=.8f,Damping=5,Inertia=.3f,Iterations=12};
for(int k=0;k<360;k++){
    float time=k*dt;
    var root=new Vector3(.08f*MathF.Sin(time*5),.15f*MathF.Sin(time*7),0);
    var turn=Quaternion.CreateFromAxisAngle(Vector3.UnitX,1.4f*MathF.Sin(time*3));
    stableGarment.Step(dt,stableSettings,root,turn,null,.15f,.004f,stab);
    if(stableGarment.MaxStretchRatio>1.5f)throw new Exception("stabilized garment stretch");
    for(int j=0;j<garmentPoints.Length;j++)if(stableGarment.IsPinned(j)&&Vector3.Distance(stableGarment.LocalVertex(j),garmentPoints[j])>1e-5f)throw new Exception("stabilized pin drift");
}
Console.WriteLine("PASS bounded pose inertia, GPose standing reference and stabilized rotating garment");

var skinRef=new GarmentSkinning.BonePose[]{
    new("root",-1,new(1,0,0),Quaternion.Identity,Vector3.One),
    new("child",0,new(0,1,0),Quaternion.Identity,Vector3.One)};
var skinPose=new GarmentSkinning.BonePose[]{
    new("root",-1,new(1,0,0),Quaternion.Identity,Vector3.One),
    new("child",0,new(1,1,0),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,MathF.PI/2),Vector3.One)};
var skinWeights=GarmentSkinning.Decode(new byte[]{128,127,0,0,0,1,0,0},1,0,8,4,8,2);
var snapshotDelta=new Vector3(.023f,-.012f,.035f);
var snapshotPose=(GarmentSkinning.BonePose[])skinPose.Clone();
snapshotPose[1]=snapshotPose[1] with { Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.7f), Scale=new(1,1.12f,.9f) };
var snapshotWeights=new[]{new[]{new GarmentSkinning.Influence(0,.3f),new GarmentSkinning.Influence(1,.7f)}};
var snapshotPalette=new[]{"root","child"};
var snapshotRest=new Vector3(.1f,1,.2f);
var snapshotOffset=GarmentSkinning.BindOffsets([snapshotDelta],snapshotWeights,snapshotPalette,skinRef,snapshotPose)[0];
Vector3 SnapshotSkin(Vector3 p)=>GarmentSkinning.Skin([p],snapshotWeights,snapshotPalette,skinRef,snapshotPose)[0];
if(Vector3.Distance(SnapshotSkin(snapshotRest+snapshotOffset)-SnapshotSkin(snapshotRest),snapshotDelta)>.00001f)
    throw new Exception("Snapshot inverse skin mismatch");
var skinOut=GarmentSkinning.Skin(new[]{new Vector3(1,2,0)},skinWeights,new[]{"root","child"},skinRef,skinPose);
// Root leaves vertex at (1,2,0), child rotates about (1,1,0) to (0,1,0).
var expectedSkin=new Vector3(128f/255,1+128f/255,0);
if(Vector3.Distance(skinOut[0],expectedSkin)>1e-5f)throw new Exception("inverse bind or blend order");
Reject(()=>GarmentSkinning.Skin(new[]{Vector3.Zero},skinWeights,new[]{"root","missing"},skinRef,skinPose));
Reject(()=>GarmentSkinning.BindModel(new[]{new GarmentSkinning.BonePose("cycle",0,Vector3.Zero,Quaternion.Identity,Vector3.One)}));
var skinMerge=GarmentSkinning.MergeParticles(new[]{Vector3.Zero,new Vector3(.01f,0,0)},new[]{0,0},1,out float skinSeam);
if(MathF.Abs(skinMerge[0].X-.005f)>1e-6f||MathF.Abs(skinSeam-.01f)>1e-6f)throw new Exception("skin seam merge");
var skinGarment=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var skinTargets=skinGarment.Rest.Select(p=>p+new Vector3(.02f,0,0)).ToArray();
skinGarment.Reset(Vector3.Zero,Quaternion.Identity,skinTargets);
skinGarment.Step(dt,new ClothSettings{Gravity=0,Body=false,Self=false},Vector3.Zero,Quaternion.Identity,null,.15f,.004f,stab,skinTargets);
for(int i=0;i<skinGarment.P.Length;i++)if(skinGarment.W[i]==0&&Vector3.Distance(skinGarment.P[i],skinTargets[i])>1e-6f)throw new Exception("dynamic skin pin drift");
Console.WriteLine("PASS candidate inverse bind LBS, weight decode, missing bone/hierarchy guards, seam merge and dynamic pins");

var animationGuide=new GarmentAnimationGuide();
if(MathF.Abs(GarmentAnimationGuide.Length(1,3,.5f,.8f,1.25f)-1.125f)>1e-6f||
   animationGuide.CarryDelta(Vector3.Zero,Vector3.One).Length()>.03501f)throw new Exception("animation guide bounds");
var guideBase=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var guideSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var guideSettings=new ClothSettings{Gravity=0,Body=false,Self=false,Stretch=.95f,Bend=.8f,Iterations=12,Damping=5,Inertia=.3f};
for(int k=0;k<240;k++){
    float phase=Math.Min(1,k/120f);
    var targetGuide=guideSim.Rest.Select(v=>v+new Vector3(0,0,Math.Clamp((.3f-v.Y)/.3f,0,1)*.06f*phase)).ToArray();
    guideBase.Step(dt,guideSettings,Vector3.Zero,Quaternion.Identity,null,.15f,.004f,null,targetGuide);
    guideSim.Step(dt,guideSettings,Vector3.Zero,Quaternion.Identity,null,.15f,.004f,null,targetGuide,animationGuide);
    for(int j=0;j<guideSim.P.Length;j++)if(guideSim.W[j]==0&&Vector3.Distance(guideSim.P[j],targetGuide[j])>1e-6f)throw new Exception("guided pin drift");
}
if(guideSim.MaxGuideError>=guideBase.MaxGuideError||!float.IsFinite(guideSim.MaxAnimatedEdgeRatio)||guideSim.MaxStretchRatio>1.5f)throw new Exception("guided target tracking");
var contactGuide=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var contactGuideTargets=(Vector3[])contactGuide.Rest.Clone();
var guideCapsule=new BodyCapsule(new(-.1f,.03f,.02f),new(.1f,.03f,.02f),.035f);
var guideContactSettings=new ClothSettings{Gravity=0,Body=true,Self=false,Iterations=10};
for(int k=0;k<60;k++){
    contactGuide.Step(dt,guideContactSettings,Vector3.Zero,Quaternion.Identity,new[]{guideCapsule},.15f,.004f,null,contactGuideTargets,animationGuide);
    if(contactGuide.MaxBodyPenetration>1e-5f)throw new Exception("guide bypassed final capsule contact");
}
Console.WriteLine($"PASS animation guide, animated constraint bounds, moving target pins and final capsule priority ({guideBase.MaxGuideError:F3} -> {guideSim.MaxGuideError:F3} m)");

var poseDiagnostic=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var compressedPose=poseDiagnostic.Rest.Select(p=>new Vector3(p.X*.1f,p.Y,p.Z)).ToArray();
var evidencePose=poseDiagnostic.InspectPose(compressedPose,Array.Empty<BodyCapsule>(),.003f);
if(evidencePose.MinEdgeRatio>.101f||evidencePose.MaxEdgeRatio<.999f||evidencePose.ShortEdges==0||evidencePose.MovableOverlap!=0)throw new Exception("posed edge evidence");
var overlapEvidence=poseDiagnostic.InspectPose(poseDiagnostic.Rest,new[]{new BodyCapsule(new(-.1f,0,0),new(-.1f,.3f,0),.035f)},.003f);
if(overlapEvidence.MovableOverlap==0||overlapEvidence.PinnedOverlap==0||overlapEvidence.MovableDepth<.037f)throw new Exception("pose overlap evidence");
var exactGuide=new GarmentAnimationGuide{PosedLengths=true};
if(MathF.Abs(exactGuide.ReferenceLength(1,.1f,false)-.1f)>1e-6f||MathF.Abs(exactGuide.ReferenceLength(1,0,true)-.05f)>1e-6f||
   MathF.Abs(exactGuide.ReferenceLength(1,10,false)-4)>1e-6f)throw new Exception("posed length bounds");
var exactTargets=poseDiagnostic.Rest.Select(p=>new Vector3(p.X*.5f,p.Y,p.Z)).ToArray();
poseDiagnostic.Reset(Vector3.Zero,Quaternion.Identity,exactTargets);
var exactSettings=new ClothSettings{Gravity=0,Body=false,Self=false,Iterations=12};
for(int k=0;k<60;k++)poseDiagnostic.Step(dt,exactSettings,Vector3.Zero,Quaternion.Identity,null,.15f,.004f,null,exactTargets,exactGuide);
if(poseDiagnostic.MaxGuideError>1e-5f||poseDiagnostic.MaxAnimatedEdgeRatio>1.001f)throw new Exception("posed metric equilibrium");
Console.WriteLine("PASS posed edge and capsule overlap diagnostics, bounded animated metric and zero-force equilibrium");

var regionalGuide=new GarmentAnimationGuide{Regional=true,PosedLengths=true,Follow=.35f,Hem=.1f};
regionalGuide.Sanitize();
if(regionalGuide.Influence(0)!=1||MathF.Abs(regionalGuide.Influence(1)-.1f)>1e-6f||
    regionalGuide.Influence(.25f)<=regionalGuide.Influence(.75f)||
    regionalGuide.Correction(Vector3.Zero,Vector3.UnitX,dt,10,.1f).Length()>=regionalGuide.Correction(Vector3.Zero,Vector3.UnitX,dt,10,1).Length())
    throw new Exception("regional influence gradient");
var regionalSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
if(regionalSim.HemCount==0||regionalSim.AnchorDistance.Max()!=1||Enumerable.Range(0,regionalSim.W.Length).Any(i=>regionalSim.W[i]==0&&regionalSim.AnchorDistance[i]!=0))
    throw new Exception("anchor path region");
var regionalTargets=(Vector3[])regionalSim.Rest.Clone();
regionalSim.Reset(Vector3.Zero,Quaternion.Identity,regionalTargets);
for(int k=0;k<120;k++){
    regionalSim.Step(dt,new ClothSettings{Gravity=0,Body=false,Self=false,Iterations=10},Vector3.Zero,Quaternion.Identity,null,.15f,.004f,null,regionalTargets,regionalGuide);
    if(regionalSim.HemRmsOffset>1e-5f)throw new Exception("regional zero-force equilibrium");
}
for(int k=0;k<60;k++){
    regionalSim.Step(dt,new ClothSettings{Gravity=9.8f,Body=false,Self=false,Iterations=10},Vector3.Zero,Quaternion.Identity,null,.15f,.004f,null,regionalTargets,regionalGuide);
    for(int i=0;i<regionalSim.P.Length;i++)if(regionalSim.W[i]==0&&regionalSim.P[i]!=regionalTargets[i])throw new Exception("regional pin drift");
}
if(!float.IsFinite(regionalSim.HemRmsOffset)||regionalSim.HemRmsOffset<=0)throw new Exception("free region has no gravity response");
Console.WriteLine("PASS mesh-geodesic regions, graded guide, fixed pins and independent gravity response");

var awareGuide=new GarmentAnimationGuide{ContactAware=true,PosedLengths=true};
awareGuide.Sanitize();
if(awareGuide.ContactWeight(0)!=1||awareGuide.ContactWeight(.015f)!=0||
   awareGuide.RecoverContactWeight(1,0,dt)!=0||
   awareGuide.RecoverContactWeight(0,1,dt)<=0||awareGuide.RecoverContactWeight(0,1,dt)>=1)
    throw new Exception("contact guide immediate suppression / gradual recovery");
var awareSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var awareTargets=(Vector3[])awareSim.Rest.Clone();
int awareIndex=Array.FindIndex(awareSim.W,w=>w>0);
var awarePoint=awareTargets[awareIndex];
var awareCaps=new[]{new BodyCapsule(awarePoint,awarePoint+new Vector3(0,0,.001f),.035f)};
var awareSettings=new ClothSettings{Gravity=0,Body=true,Self=false,Iterations=10};
awareSim.Reset(Vector3.Zero,Quaternion.Identity,awareTargets);
awareSim.Step(dt,awareSettings,Vector3.Zero,Quaternion.Identity,awareCaps,.15f,.004f,null,awareTargets,awareGuide);
if(awareSim.SuppressedNodes==0||awareSim.MinimumContactWeight>1e-6f||awareSim.MaxBodyPenetration>1e-5f||
   Enumerable.Range(0,awareSim.W.Length).Any(i=>awareSim.W[i]==0&&awareSim.P[i]!=awareTargets[i]))
    throw new Exception("contact-aware solver suppression, collision or pin guard");
var distantCaps=new[]{new BodyCapsule(new(2,2,2),new(2,2.1f,2),.035f)};
awareSim.Step(dt,awareSettings,Vector3.Zero,Quaternion.Identity,distantCaps,.15f,.004f,null,awareTargets,awareGuide);
if(awareSim.MinimumContactWeight<=0||awareSim.MinimumContactWeight>=1)throw new Exception("contact-aware recovery");
awareSettings.Body=false;
awareSim.Step(dt,awareSettings,Vector3.Zero,Quaternion.Identity,awareCaps,.15f,.004f,null,awareTargets,awareGuide);
if(awareSim.SuppressedNodes!=0||awareSim.MinimumContactWeight!=1)throw new Exception("contact bypass must disable suppression");
Console.WriteLine("PASS contact-aware target attenuation, recovery, fixed pins and projection bypass");

var surfPts=new[]{new Vector3(-.1f,0,0),new Vector3(.1f,0,0),new Vector3(0,.2f,0)};
var surfCaps=new[]{new BodyCapsule(new(0,.06f,-.02f),new(0,.06f,-.02f),.035f)};
var surfFaces=new[]{(0,1,2)};
var surfW=new[]{1f,1f,0f};
var surfPrevious=(Vector3[])surfPts.Clone();var surfNormals=new Vector3[3];
if(surfPts.Any(v=>GarmentContacts.Penetration(v,surfCaps[0],.003f)>0))throw new Exception("surface fixture vertices must be clear");
var surfInitial=GarmentSurfaceContacts.Inspect(surfPts,surfW,surfFaces,surfCaps,.003f);
if(surfInitial.MovablePairs!=1||MathF.Abs(surfInitial.MovableDepth-.018f)>1e-5f)throw new Exception("interior surface contact missed");
for(int i=0;i<40;i++)GarmentSurfaceContacts.Project(surfPts,surfPrevious,surfW,surfNormals,surfFaces,surfCaps,.003f,.02f);
if(GarmentSurfaceContacts.Inspect(surfPts,surfW,surfFaces,surfCaps,.003f).MovableDepth>1e-4f||surfPts[2]!=surfPrevious[2])throw new Exception("surface resolution or pin drift");
var surfBlocked=GarmentSurfaceContacts.Inspect(surfPrevious,new float[3],surfFaces,surfCaps,.003f);
if(surfBlocked.BlockedPairs!=1||surfBlocked.MovablePairs!=0)throw new Exception("blocked surface evidence");
var surfCross=GarmentSurfaceContacts.Measure(surfPrevious[0],surfPrevious[1],surfPrevious[2],new(0,.05f,-.1f),new(0,.05f,.1f));
if(surfCross.Distance>1e-6f||MathF.Abs(surfCross.Barycentric.X+surfCross.Barycentric.Y+surfCross.Barycentric.Z-1)>1e-6f)throw new Exception("segment face intersection");
var surfDegenerate=GarmentSurfaceContacts.Measure(Vector3.Zero,Vector3.Zero,Vector3.UnitX,new(0,.1f,0),new(0,.1f,0));
if(MathF.Abs(surfDegenerate.Distance-.1f)>1e-6f)throw new Exception("degenerate surface distance");
var surfParallel=GarmentSurfaceContacts.Measure(surfPrevious[0],surfPrevious[1],surfPrevious[2],new(-.2f,.06f,.01f),new(.2f,.06f,.01f));
if(MathF.Abs(surfParallel.Distance-.01f)>1e-6f)throw new Exception("parallel segment face distance");
var surfaceSolver=new GarmentXpbd(surfPrevious,new[]{0,1,2},new[]{true,true,true},.2f);
var surfSettings=new ClothSettings{Gravity=0,Body=true,Self=false,Iterations=12};
surfaceSolver.Step(dt,surfSettings,Vector3.Zero,Quaternion.Identity,surfCaps,surfaceContact:true);
if(surfaceSolver.SurfaceProjections==0||surfaceSolver.SurfaceResidual==null||surfaceSolver.P[surfaceSolver.VertexToNode[2]]!=surfPrevious[2])throw new Exception("surface solver integration");
surfaceSolver.Step(dt,surfSettings,Vector3.Zero,Quaternion.Identity,surfCaps,surfaceContact:false);
if(surfaceSolver.SurfaceProjections!=0||surfaceSolver.SurfaceResidual!=null)throw new Exception("surface disable diagnostics");
Console.WriteLine("PASS discrete capsule triangle interior/edge contacts, pin protection, blocked diagnostics and optional solver integration");

var reliefPoints=new[]{new Vector3(-.1f,0,0),new Vector3(.1f,0,0),new Vector3(0,.15f,0),new Vector3(0,.2f,0),new Vector3(-.1f,.15f,0)};
var reliefSolver=new GarmentXpbd(reliefPoints,new[]{0,1,2,0,2,4,2,3,4},new[]{true,true,true,true,false},.4f);
if(!reliefSolver.IsReliefEligible(2)||reliefSolver.IsReliefEligible(3)||reliefSolver.IsReliefEligible(4))throw new Exception("anchor relief eligibility");
var reliefTargets=(Vector3[])reliefSolver.Rest.Clone();
var reliefCaps=new[]{new BodyCapsule(new(0,.15f,-.01f),new(0,.15f,-.01f),.035f)};
var reliefSettings=new ClothSettings{Gravity=0,Body=true,Self=false,Iterations=10};
reliefSolver.Step(dt,reliefSettings,Vector3.Zero,Quaternion.Identity,reliefCaps,targets:reliefTargets);
float reliefBefore=reliefSolver.MaxPinnedPenetration;
reliefSolver.Reset(Vector3.Zero,Quaternion.Identity,reliefTargets);
reliefSolver.Step(dt,reliefSettings,Vector3.Zero,Quaternion.Identity,reliefCaps,targets:reliefTargets,pinRelief:true,pinReliefLimit:.02f);
if(reliefSolver.RelievedPins!=1||reliefSolver.MaxPinRelief>.020001f||reliefSolver.MaxPinnedPenetration>=reliefBefore||
   reliefSolver.P[reliefSolver.VertexToNode[3]]!=reliefPoints[3]||reliefSolver.P[reliefSolver.VertexToNode[4]]!=reliefPoints[4])
    throw new Exception("bounded pin relief, overlap improvement or protected anchor drift");
reliefSettings.Body=false;
reliefSolver.Step(dt,reliefSettings,Vector3.Zero,Quaternion.Identity,reliefCaps,targets:reliefTargets,pinRelief:true);
if(reliefSolver.RelievedPins!=0||reliefSolver.P[reliefSolver.VertexToNode[2]]!=reliefPoints[2])throw new Exception("pin relief bypass");
Console.WriteLine("PASS optional bounded lower-anchor target relief and hard-pin protection");

var sideProbe=new GarmentSideContacts();
var sideCaps=new[]{new BodyCapsule(new(0,-.2f,0),new(0,.2f,0),.05f)};
var sidePoints=new[]{new Vector3(.055f,0,0),new Vector3(.055f,.1f,0)};
var sideWeights=new[]{1f,0f};
sideProbe.Begin(sidePoints,sideWeights,sideCaps,dt,.003f,.02f);
sideProbe.End(sidePoints,sideWeights,sideCaps);
sideProbe.Begin(sidePoints,sideWeights,sideCaps,dt,.003f,.02f);
sidePoints[0]=new(-.055f,0,0);
for(int k=0;k<12;k++)sidePoints[0]=sideProbe.Project(0,0,sidePoints[0],sideCaps[0],out _);
sideProbe.End(sidePoints,sideWeights,sideCaps);
if(sideProbe.Detected!=1||sideProbe.Corrected!=1||sideProbe.Pending!=1||sideProbe.MaxPairShift>.02001f||
    GarmentContacts.Penetration(sidePoints[0],sideCaps[0],.003f)>1e-6f||sidePoints[1]!=new Vector3(.055f,.1f,0))
    throw new Exception("side reversal, bounded correction or pin guard");
float sideInitialX=sidePoints[0].X;
for(int k=0;k<12;k++){
    sideProbe.Begin(sidePoints,sideWeights,sideCaps,dt,.003f,.02f);
    for(int it=0;it<12;it++)sidePoints[0]=sideProbe.Project(0,0,sidePoints[0],sideCaps[0],out _);
    sideProbe.End(sidePoints,sideWeights,sideCaps);
}
if(sidePoints[0].X<=sideInitialX||GarmentContacts.Penetration(sidePoints[0],sideCaps[0],.003f)>1e-6f)throw new Exception("side recovery progression");
sideProbe.Clear();
sidePoints[0]=new(-.055f,0,0);
sideProbe.Begin(sidePoints,sideWeights,sideCaps,dt,.003f,.02f);
var sideNoHistory=sideProbe.Project(0,0,sidePoints[0],sideCaps[0],out bool sideNoHit);
if(sideNoHit||sideNoHistory!=sidePoints[0])throw new Exception("side reset");
sideProbe.End(sidePoints,sideWeights,sideCaps);
var sideMovedCaps=new[]{new BodyCapsule(new(1,-.2f,0),new(1,.2f,0),.05f)};
sideProbe.Begin(sidePoints,sideWeights,sideMovedCaps,dt,.003f,.02f);
if(sideProbe.HistoryResets!=1)throw new Exception("side discontinuity reset");
Console.WriteLine("PASS bounded near-surface side history, clear-point protection and discontinuity reset");

var sampleTiming=new GarmentSampleTiming();
int sampleCount=0;
for(int i=0;i<600;i++){
    double now=i/60.0;
    if(sampleTiming.Due(now,30)){sampleTiming.Record(now,true,.2,.4);sampleCount++;}
}
if(sampleCount!=300||Math.Abs(sampleTiming.Rates(599/60.0).AttemptHz-30)>1)throw new Exception("30Hz frame quantized cadence");
sampleTiming.Reset();sampleCount=0;
for(int i=0;i<600;i++)if(sampleTiming.Due(i/60.0,120))sampleCount++;
if(sampleCount!=600)throw new Exception("no catchup above preview update rate");
sampleTiming.Reset();
if(!sampleTiming.Due(0,10)||sampleTiming.Due(.05,10)||!sampleTiming.Due(.55,10)||sampleTiming.Due(.55,10))throw new Exception("skip missed reads");
sampleTiming.Record(.55,false,1,2);sampleTiming.Record(.65,true,3,4);
if(sampleTiming.Failed!=1||sampleTiming.Valid!=1||sampleTiming.ConsecutiveFailures!=0||sampleTiming.MeanReadMs!=2||Math.Abs(sampleTiming.AgeMs(.7)-50)>1e-6)throw new Exception("sampling evidence");
sampleTiming.RecordStep(1,2,3);sampleTiming.ForceNext();
if(!sampleTiming.Due(.66,10)||sampleTiming.SideCorrected!=2||sampleTiming.SolverSteps!=1)throw new Exception("force next preserves totals");
sampleTiming.Reset();
if(sampleTiming.Attempts!=0||sampleTiming.SideDetected!=0||sampleTiming.LastValidTime!=-1)throw new Exception("sampling reset");
Console.WriteLine("PASS bounded sampling cadence, missed-slot skipping, valid/read timing and cumulative side evidence");

var poseTimeline=new GarmentPoseTimeline();
var poseNodes=new[]{Vector3.Zero};
var poseCaps=new[]{new BodyCapsule(Vector3.Zero,Vector3.UnitY,.1f)};
var sceneStart=new GarmentPoseTimeline.SceneFrame(new(100,20,-80),Quaternion.Identity,Vector3.One);
var sceneEnd=sceneStart with {Position=new(102,20,-80),Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI/2),Scale=new(1,3,1)};
poseTimeline.Add(new(1,Vector3.Zero,Quaternion.Identity,Quaternion.Identity,poseCaps,poseNodes,poseNodes,Vector3.Zero,sceneStart));
poseNodes[0]=Vector3.UnitX;
poseTimeline.Add(new(1.1,Vector3.UnitX,Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI/2),Quaternion.Identity,
    new[]{new BodyCapsule(Vector3.Zero,Vector3.UnitX,.1f)},poseNodes,poseNodes,Vector3.UnitY,sceneEnd));
var middlePose=poseTimeline.Evaluate(1.05);
if(middlePose.Scene is not {} sceneMid || !sceneMid.Valid ||
    Vector3.Distance(Vector3.Transform(middlePose.PelvisTranslation,sceneMid.ModelToWorld),new(101,20.707107f,-79.29289f))>.0001f)
    throw new Exception("World cloth pitch, scale and synchronized pelvis translation");
if(Vector3.Distance(middlePose.Origin,Vector3.UnitX*.5f)>1e-5f||
    Vector3.Distance(middlePose.Nodes[0],Vector3.UnitX*.5f)>1e-5f||
    Vector3.Distance(middlePose.Render[0],middlePose.Nodes[0])>1e-6f||
    MathF.Abs(Vector3.Distance(middlePose.Capsules[0].A,middlePose.Capsules[0].B)-1)>1e-5f||
    Vector3.Distance(Vector3.Transform(Vector3.UnitZ,middlePose.Rotation),new Vector3(.7071068f,0,.7071068f))>1e-5f)
    throw new Exception("synchronized pose interpolation");
if(poseTimeline.Evaluate(.9).Nodes[0]!=Vector3.Zero||poseTimeline.Evaluate(2).Time!=1.1||
    poseTimeline.HeldOldest!=1||poseTimeline.HeldNewest!=1||poseTimeline.Interpolated!=1)throw new Exception("pose timeline holds / ownership");
poseTimeline.Add(new(2,Vector3.Zero,Quaternion.Identity,Quaternion.Identity,poseCaps,poseNodes,poseNodes));
if(poseTimeline.Count!=1)throw new Exception("pose timeline discontinuity");
for(int k=1;k<80;k++)poseTimeline.Add(new(2+k*.01,Vector3.Zero,Quaternion.Identity,Quaternion.Identity,poseCaps,poseNodes,poseNodes));
if(poseTimeline.Count!=64)throw new Exception("pose timeline budget");
poseTimeline.Clear();if(poseTimeline.Count!=0||poseTimeline.HeldNewest!=0)throw new Exception("pose timeline clear");
Console.WriteLine("PASS timestamped pose interpolation, rigid rotations, capsule length, sample holds and bounded history");

var splitMetricGuide=new GarmentAnimationGuide{Regional=true,PosedLengths=true,HemMetric=.7f,HemStretchMetric=1,HemBendMetric=.35f};
static bool MetricNear(float a,float b)=>MathF.Abs(a-b)<1e-5f;
if(!MetricNear(splitMetricGuide.Metric(2,1,1,false),1.7f)||!MetricNear(splitMetricGuide.Metric(2,1,1,true),1.7f))
    throw new Exception("legacy shared metric changed");
splitMetricGuide.SeparateHemMetrics=true;
if(!MetricNear(splitMetricGuide.Metric(2,1,1,false),2)||!MetricNear(splitMetricGuide.Metric(2,1,1,true),1.35f)||
   !MetricNear(splitMetricGuide.Metric(2,1,0,true),2)||!MetricNear(splitMetricGuide.Metric(2,1,.5f,true),1.675f)||
   !MetricNear(splitMetricGuide.MetricRetention(1,true),.35f))throw new Exception("independent hem metrics / anchor gradient");
splitMetricGuide.HemBendMetric=0;
if(!MetricNear(splitMetricGuide.Metric(.5f,1,1,true),1)||!MetricNear(splitMetricGuide.Metric(.5f,1,1,false),.5f))throw new Exception("rest bend / animated stretch endpoints");
splitMetricGuide.HemStretchMetric=float.NaN;splitMetricGuide.HemBendMetric=-2;splitMetricGuide.Sanitize();
if(splitMetricGuide.HemStretchMetric!=1||splitMetricGuide.HemBendMetric!=0)throw new Exception("split metric sanitation");
splitMetricGuide.Regional=false;
if(splitMetricGuide.Metric(2,1,1,true)!=2||splitMetricGuide.MetricRetention(1,true)!=1)throw new Exception("regional bypass");
splitMetricGuide.Regional=true;splitMetricGuide.HemBendMetric=.35f;
var splitSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var splitTargets=(Vector3[])splitSim.Rest.Clone();
splitSim.Reset(Vector3.Zero,Quaternion.Identity,splitTargets);
for(int k=0;k<30;k++)splitSim.Step(dt,new ClothSettings{Gravity=0,Body=false,Self=false,Iterations=10},Vector3.Zero,Quaternion.Identity,targets:splitTargets,guide:splitMetricGuide);
if(splitSim.MaxGuideError>1e-5f)throw new Exception("split rest equilibrium");
for(int k=0;k<60;k++){
    splitSim.Step(dt,new ClothSettings{Gravity=9.8f,Body=false,Self=false,Iterations=10},Vector3.Zero,Quaternion.Identity,targets:splitTargets,guide:splitMetricGuide);
    for(int i=0;i<splitSim.P.Length;i++)if(splitSim.W[i]==0&&splitSim.P[i]!=splitTargets[i])throw new Exception("split pin drift");
}
if(!float.IsFinite(splitSim.HemRmsOffset)||splitSim.HemRmsOffset<=0)throw new Exception("split gravity response");
Console.WriteLine("PASS independent regional stretch/bend references, legacy mode, sanitation, equilibrium and pins");

var airPoints=new[]{new Vector3(-.1f,0,0),new Vector3(.1f,0,0),new Vector3(0,0,.2f)};
var airFaces=new[]{(0,1,2)};
var airW=new[]{1f,1f,0f};var airV=new Vector3[3];var airA=new Vector3[3];
var airSettings=new GarmentAirSettings{Density=.12f,Pressure=1.2f,TangentialDrag=0,MaxAcceleration=60};
var airProbe=new GarmentAerodynamics(airPoints,airFaces);
airProbe.Compute(airPoints,airV,airW,airSettings,airA);
if(airA.Any(a=>a!=Vector3.Zero)||airProbe.Last.ActiveFaces!=0)throw new Exception("still air at rest");
Array.Fill(airV,new Vector3(0,-2,0));
airProbe.Compute(airPoints,airV,airW,airSettings,airA);
float fallAccel=airA[0].Y;
if(MathF.Abs(fallAccel-24.5f)>1e-3f||airA[2]!=Vector3.Zero||airProbe.Last.ActiveFaces!=1)throw new Exception("falling cloth pressure or fixed particle");
var reverseAir=new GarmentAerodynamics(airPoints,new[]{(0,2,1)});
reverseAir.Compute(airPoints,airV,airW,airSettings,airA);
if(MathF.Abs(airA[0].Y-fallAccel)>1e-5f)throw new Exception("two-sided winding independence");
Array.Fill(airV,new Vector3(0,2,0));
airProbe.Compute(airPoints,airV,airW,airSettings,airA);
if(MathF.Abs(airA[0].Y+fallAccel)>1e-5f)throw new Exception("rising cloth pressure");
airSettings.Density=.24f;airProbe.Compute(airPoints,airV,airW,airSettings,airA);
if(MathF.Abs(airA[0].Y+fallAccel/2)>1e-4f)throw new Exception("areal density scaling");
airSettings.MaxAcceleration=5;airProbe.Compute(airPoints,airV,airW,airSettings,airA);
if(airA[0].Length()>5.00001f||airProbe.Last.LimitedNodes!=2)throw new Exception("air acceleration cap");
var airSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var noAirSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var airSimSettings=new ClothSettings{Gravity=0,Body=false,Self=false,Inertia=0,Iterations=10};
var airSimParams=new GarmentAirSettings{WindY=1, TangentialDrag=.2f};
for(int k=0;k<30;k++){
    var origin=new Vector3(0,-2*dt*(k+1),0);
    airSim.Step(dt,airSimSettings,origin,Quaternion.Identity,air:airSimParams);
    noAirSim.Step(dt,airSimSettings,origin,Quaternion.Identity);
    for(int i=0;i<airSim.P.Length;i++)if(airSim.W[i]==0&&airSim.P[i]!=airSim.Rest[i]+origin)throw new Exception("air integration pin drift");
}
if(airSim.AirEvidence.ActiveFaces==0||airSim.FrameVerticalSpeed>=0||!float.IsFinite(airSim.HemMeanVerticalOffset)||
   airSim.P.Zip(noAirSim.P).Max(pair=>Vector3.Distance(pair.First,pair.Second))<=1e-5f)throw new Exception("air solver integration");
airSim.Step(dt,airSimSettings,new(0,-2*dt*31,0),Quaternion.Identity);
if(airSim.AirEvidence.ActiveFaces!=0)throw new Exception("air disable diagnostics");
Console.WriteLine("PASS two-sided aerodynamic pressure, density, limits, fixed pins and optional solver integration");

var inputFilter=new GarmentAirInput(2);
var inputSettings=new GarmentAirSettings{MaxAirSpeed=8,InputTimeConstant=.045f};
var inputV=new[]{Vector3.Zero,Vector3.Zero};
inputFilter.Apply(inputV,inputSettings,dt,false);
Array.Fill(inputV,new Vector3(0,-25,0));inputFilter.Apply(inputV,inputSettings,dt,true);
if(!inputFilter.Rejected||inputFilter.RawMaxSpeed!=25||inputFilter.FilteredMaxSpeed>1e-6f)throw new Exception("air discontinuity guard");
Array.Fill(inputV,new Vector3(0,-2,0));inputFilter.Apply(inputV,inputSettings,dt,false);
if(inputFilter.Rejected||inputFilter.FilteredMaxSpeed<=0||inputFilter.FilteredMaxSpeed>=2)throw new Exception("air smooth response");
for(int i=0;i<60;i++){Array.Fill(inputV,new Vector3(0,-2,0));inputFilter.Apply(inputV,inputSettings,dt,false);}
if(MathF.Abs(inputFilter.FilteredMaxSpeed-2)>.01f)throw new Exception("air steady speed");
inputFilter.Reset();Array.Fill(inputV,new Vector3(0,-2,0));inputFilter.Apply(inputV,inputSettings,dt,false);
if(MathF.Abs(inputFilter.FilteredMaxSpeed-2)>1e-5f)throw new Exception("air history reset");
inputSettings.FilterInput=false;Array.Fill(inputV,new Vector3(0,-25,0));inputFilter.Apply(inputV,inputSettings,dt,true);
if(inputV[0].Y!=-25||inputFilter.Rejected)throw new Exception("air legacy bypass");
var spreadSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var spreadQ=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.7f);
spreadSim.Reset(new Vector3(1,2,3),spreadQ);
spreadSim.Step(dt,new ClothSettings{Gravity=0,Body=false,Self=false},new Vector3(1,2,3),spreadQ);
if(!float.IsFinite(spreadSim.HemRestRadius)||MathF.Abs(spreadSim.HemSolvedRadius-spreadSim.HemRestRadius)>1e-5f)throw new Exception("hem spread rigid invariance");
Console.WriteLine("PASS filtered air input, discontinuity rejection, bypass and rigid-invariant hem spread");

var hingePoints=new[]{new Vector3(.03f,.02f,.01f),new Vector3(.2f,.04f,.02f),new Vector3(.1f,.16f,.03f),new Vector3(.09f,-.11f,.09f)};
if(!GarmentHinge.Evaluate(hingePoints[0],hingePoints[1],hingePoints[2],hingePoints[3],out float hingeAngle,out var hga,out var hgb,out var hgc,out var hgd))throw new Exception("valid hinge");
var gradients=new[]{hga,hgb,hgc,hgd};
for(int i=0;i<4;i++)for(int j=0;j<3;j++){
    var direction=j==0?Vector3.UnitX:j==1?Vector3.UnitY:Vector3.UnitZ;
    var plus=(Vector3[])hingePoints.Clone();var minus=(Vector3[])hingePoints.Clone();
    plus[i]+=direction*.00001f;minus[i]-=direction*.00001f;
    var probeHinge=new GarmentHinge(0,1,2,3,hingeAngle);
    if(!probeHinge.Measure(plus,out float ap)||!probeHinge.Measure(minus,out float am)||
       MathF.Abs(GarmentHinge.Wrap(ap-am)/.00002f-Vector3.Dot(gradients[i],direction))>.04f)throw new Exception("dihedral analytical gradient");
}
var flatHinge=new GarmentHinge(0,1,2,3,0);
var hWeights=new[]{0f,0f,1f,1f};
for(int k=0;k<80;k++){
    var before=(Vector3[])hingePoints.Clone();
    if(!flatHinge.Solve(hingePoints,hWeights,0,.005f))throw new Exception("hinge solve");
    if(hingePoints[0]!=before[0]||hingePoints[1]!=before[1]||hingePoints.Zip(before).Any(pair=>Vector3.Distance(pair.First,pair.Second)>.005001f))throw new Exception("hinge pinned or bounded projection");
}
if(!flatHinge.Measure(hingePoints,out float hingeAfter)||MathF.Abs(hingeAfter)>.001f)throw new Exception("hinge convergence");
if(GarmentHinge.Evaluate(Vector3.Zero,Vector3.Zero,Vector3.UnitX,Vector3.UnitY,out _,out _,out _,out _,out _))throw new Exception("degenerate hinge guard");
var angularSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
if(angularSim.HingeCount==0)throw new Exception("indexed hinge adjacency");
var angularSettings=new ClothSettings{Gravity=0,Body=false,Self=false,Bend=.8f};
angularSim.Step(dt,angularSettings,Vector3.Zero,Quaternion.Identity,angularBend:true);
if(angularSim.MaxDisplacement>1e-5f||angularSim.HingeRmsError>1e-4f)throw new Exception("angular rest equilibrium");
angularSettings.Gravity=9.8f;
for(int k=0;k<30;k++)angularSim.Step(dt,angularSettings,Vector3.Zero,Quaternion.Identity,angularBend:true);
if(!float.IsFinite(angularSim.HingeRmsError)||angularSim.HemRmsOffset<=0||angularSim.P.Where((v,i)=>angularSim.W[i]==0&&v!=angularSim.Rest[i]).Any())throw new Exception("angular solver gravity / pins");
Console.WriteLine("PASS signed dihedral gradients, bounded projection, degenerate guard, equilibrium and pins");

var areaTest=new GarmentArea(0,1,2,.005f);
var areaPoints=new[]{Vector3.Zero,new Vector3(.1f,0,0),new Vector3(0,.03f,0)};
var areaWeights=new[]{0f,0f,1f};
areaTest.Begin();
for(int k=0;k<40;k++){
    var before=areaPoints[2];
    if(!areaTest.Solve(areaPoints,areaWeights,.85f,1.25f,0,.003f))throw new Exception("area compression solve");
    if(areaPoints[0]!=Vector3.Zero||areaPoints[1]!=new Vector3(.1f,0,0)||Vector3.Distance(before,areaPoints[2])>.003001f)throw new Exception("area pin or cap");
}
if(MathF.Abs(areaTest.Ratio(areaPoints)-.85f)>1e-4f)throw new Exception("area lower band convergence");
areaPoints[2]=new Vector3(0,.2f,0);areaTest.Begin();
for(int k=0;k<40;k++)areaTest.Solve(areaPoints,areaWeights,.85f,1.25f,0,.003f);
if(MathF.Abs(areaTest.Ratio(areaPoints)-1.25f)>1e-4f)throw new Exception("area upper band convergence");
areaPoints[2]=new Vector3(0,.1f,0);areaTest.Begin();var areaBefore=areaPoints[2];
areaTest.Solve(areaPoints,areaWeights,.85f,1.25f,0,.003f);
if(areaPoints[2]!=areaBefore)throw new Exception("area band no force");
areaPoints[2]=Vector3.Zero;
if(areaTest.Solve(areaPoints,areaWeights,.85f,1.25f,0,.003f))throw new Exception("degenerate area guard");
if(GarmentShapeSettings.CreaseWeight(0)!=0||GarmentShapeSettings.CreaseWeight(MathF.PI/2)!=1||
   MathF.Abs(GarmentShapeSettings.CreaseWeight(MathF.PI/4)-.5f)>1e-5f)throw new Exception("rest crease ramp");
var shapeParams=new GarmentShapeSettings{AreaStiffness=float.NaN,MinAreaRatio=2,MaxAreaRatio=0,CreaseBoost=9};
shapeParams.Sanitize();
if(shapeParams.AreaStiffness!=.75f||shapeParams.MinAreaRatio!=1||shapeParams.MaxAreaRatio!=1||shapeParams.CreaseBoost!=5)throw new Exception("shape sanitation");
var shapeSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var shapeTestSettings=new ClothSettings{Gravity=0,Body=false,Self=false,Bend=.8f};
var shapeDefaults=new GarmentShapeSettings();
shapeSim.Step(dt,shapeTestSettings,Vector3.Zero,Quaternion.Identity,angularBend:true,shape:shapeDefaults);
if(shapeSim.AreaCount==0||shapeSim.AreaBelow!=0||shapeSim.AreaAbove!=0||shapeSim.MaxDisplacement>1e-5f)throw new Exception("shape rest equilibrium");
shapeTestSettings.Gravity=9.8f;
for(int k=0;k<30;k++)shapeSim.Step(dt,shapeTestSettings,Vector3.Zero,Quaternion.Identity,angularBend:true,shape:shapeDefaults);
if(!float.IsFinite(shapeSim.AreaMinRatio)||shapeSim.P.Where((v,i)=>shapeSim.W[i]==0&&v!=shapeSim.Rest[i]).Any())throw new Exception("shape solver gravity and pins");
shapeSim.Step(dt,shapeTestSettings,Vector3.Zero,Quaternion.Identity,angularBend:true);
if(shapeSim.ReinforcedHinges!=0||shapeSim.AreaBelow!=0||shapeSim.AreaAbove!=0)throw new Exception("shape bypass");
Console.WriteLine("PASS local area band, compression/extension, pins, bounded shifts, crease ramp and optional integration");

var adaptSettings=new GarmentAdaptiveSettings();
var adaptState=new GarmentAdaptiveState();
for(int k=0;k<120;k++)adaptState.Update(new Vector3(3,0,0),false,dt,adaptSettings);
if(adaptState.HemMultiplier>.36f||adaptState.Influence(0)!=1||adaptState.Influence(1)<.34f)throw new Exception("adaptive motion gradient");
float previousMotion=adaptState.Motion;
adaptState.Update(new Vector3(0,-25,0),false,dt,adaptSettings);
if(!adaptState.Rejected||adaptState.Motion!=previousMotion)throw new Exception("adaptive discontinuity hold");
for(int k=0;k<120;k++)adaptState.Update(Vector3.Zero,false,dt,adaptSettings);
if(adaptState.HemMultiplier<.99f)throw new Exception("adaptive recovery");
adaptState.Update(Vector3.One,false,dt,null);
if(adaptState.HemMultiplier!=1||adaptState.Motion!=0)throw new Exception("adaptive bypass");
var metricRest=new[]{.1f,.1f,MathF.Sqrt(.02f),.1f};
var metricFace=new GarmentMetricCoordinator.Face(0,1,2,.005f);
var metricTest=new GarmentMetricCoordinator(metricRest,new[]{metricFace});
var metricLengths=metricRest.Select(x=>x*1.8f).ToArray();
metricTest.Apply(metricLengths,.85f,1.25f,1);
if(metricTest.Last.ConflictsBefore!=1||metricTest.Last.ConflictsAfter!=0||metricTest.Last.ChangedEdges!=3||metricLengths[3]!=metricRest[3]*1.8f)
    throw new Exception("adaptive metric conflict or excluded edge");
metricLengths=metricRest.Select(x=>x*.4f).ToArray();
metricTest.Apply(metricLengths,.85f,1.25f,1);
if(metricTest.Last.ConflictsAfter!=0)throw new Exception("adaptive metric compression");
metricLengths=metricRest.Select(x=>x*1.8f).ToArray();var metricUnchanged=(float[])metricLengths.Clone();
metricTest.Apply(metricLengths,.85f,1.25f,0);
if(!metricLengths.SequenceEqual(metricUnchanged)||metricTest.Last.ChangedEdges!=0)throw new Exception("adaptive metric strength zero");
if(GarmentMetricCoordinator.Area(3,1,1)!=0)throw new Exception("invalid metric triangle");
var adaptiveSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var adaptiveTargets=(Vector3[])adaptiveSim.Rest.Clone();
var adaptiveClothSettings=new ClothSettings{Gravity=0,Body=false,Self=false,Bend=.8f};
var adaptiveGuide=new GarmentAnimationGuide{PosedLengths=true,Regional=true};
adaptiveSim.Step(dt,adaptiveClothSettings,Vector3.Zero,Quaternion.Identity,targets:adaptiveTargets,guide:adaptiveGuide,angularBend:true,shape:new GarmentShapeSettings(),adaptive:adaptSettings);
if(adaptiveSim.MaxDisplacement>1e-5f||adaptiveSim.MetricEvidence.ConflictsAfter!=0)throw new Exception("adaptive rest equilibrium");
for(int k=0;k<30;k++){
    var origin=new Vector3((k+1)*dt*2,0,0);
    adaptiveSim.Step(dt,adaptiveClothSettings,origin,Quaternion.Identity,targets:adaptiveTargets,guide:adaptiveGuide,angularBend:true,shape:new GarmentShapeSettings(),adaptive:adaptSettings);
    if(adaptiveSim.P.Where((v,i)=>adaptiveSim.W[i]==0&&v!=adaptiveSim.Rest[i]+origin).Any())throw new Exception("adaptive moving pins");
}
if(adaptiveSim.AdaptiveState.HemMultiplier>=1||!float.IsFinite(adaptiveSim.MaxDisplacement))throw new Exception("adaptive integration");
adaptiveSim.Reset(Vector3.Zero,Quaternion.Identity);
if(adaptiveSim.AdaptiveState.HemMultiplier!=1||adaptiveSim.MetricEvidence.Eligible!=0)throw new Exception("adaptive reset");
Console.WriteLine("PASS adaptive motion gradient, discontinuity, recovery, metric conflict coordination, excluded edges and pins");

var ccdCap=new BodyCapsule(new Vector3(0,-.1f,0),new Vector3(0,.1f,0),.03f);
var ccdStart=new Vector3(-.1f,0,0);var ccdEnd=new Vector3(.1f,0,0);
if(ccdCap.Project(ccdEnd,.003f,out bool ccdDiscrete)!=ccdEnd||ccdDiscrete)throw new Exception("expected discrete tunneling fixture");
if(GarmentCcd.Sweep(ccdStart,ccdEnd,ccdCap,ccdCap,.003f,out var ccdHit)!=GarmentCcd.Result.Hit||
   MathF.Abs(ccdHit.Time-.335f)>.002f||ccdHit.Normal.X>-.99f)throw new Exception("static capsule sweep");
var ccdFrom=new BodyCapsule(new Vector3(-.075f,-.1f,0),new Vector3(-.075f,.1f,0),.03f);
var ccdTo=new BodyCapsule(new Vector3(.075f,-.1f,0),new Vector3(.075f,.1f,0),.03f);
if(GarmentCcd.Sweep(Vector3.Zero,Vector3.Zero,ccdFrom,ccdTo,.003f,out var movingHit)!=GarmentCcd.Result.Hit||
   MathF.Abs(movingHit.Time-.28f)>.002f||movingHit.Normal.X<.99f)throw new Exception("moving capsule sweep");
if(GarmentCcd.Sweep(new(-.1f,0,.07f),new(.1f,0,.07f),ccdCap,ccdCap,.003f,out _)!=GarmentCcd.Result.Clear||
   GarmentCcd.Sweep(Vector3.Zero,ccdEnd,ccdCap,ccdCap,.003f,out _)!=GarmentCcd.Result.InitiallyInside)throw new Exception("CCD miss and initial overlap");
var ccdSystem=new GarmentCcd(2);
var ccdPoints=new[]{new Vector3(-.075f,0,0),new Vector3(-.075f,0,0)};
var ccdWeights=new[]{1f,0f};var ccdNormals=new Vector3[2];var ccdCaps=new[]{ccdCap};
ccdSystem.Begin(ccdPoints,ccdCaps,.003f,false);ccdSystem.Detect(ccdPoints,ccdWeights,ccdCaps,.003f);
if(ccdSystem.Hits!=0)throw new Exception("CCD first history");
ccdSystem.Begin(ccdPoints,ccdCaps,.003f,false);Array.Fill(ccdPoints,new Vector3(.075f,0,0));
ccdSystem.Detect(ccdPoints,ccdWeights,ccdCaps,.003f);ccdSystem.Project(ccdPoints,ccdNormals);ccdSystem.Inspect(ccdPoints);
if(ccdSystem.Hits!=1||ccdSystem.Corrected!=1||ccdSystem.Residual!=0||ccdPoints[0].X>-.03299f||ccdPoints[1].X!=.075f||
   ccdSystem.TotalCorrected!=1)throw new Exception("CCD correction and pins");
ccdSystem.Begin(ccdPoints,ccdCaps,.003f,true);ccdSystem.Detect(ccdPoints,ccdWeights,ccdCaps,.003f);
if(ccdSystem.Hits!=0||ccdSystem.HistoryResets!=1)throw new Exception("CCD discontinuity");
ccdSystem.Clear();if(ccdSystem.TotalHits!=0)throw new Exception("CCD reset");
var ccdSim=new GarmentXpbd(garmentPoints,garmentIndices,Enumerable.Repeat(true,garmentPoints.Length).ToArray(),.2f);
var ccdSettings=new ClothSettings{Gravity=0,Body=true,Self=false};
var farCaps=new[]{new BodyCapsule(new Vector3(2,-.1f,0),new Vector3(2,.1f,0),.03f)};
for(int k=0;k<5;k++)ccdSim.Step(dt,ccdSettings,Vector3.Zero,Quaternion.Identity,farCaps,continuousContact:true);
if(ccdSim.MaxDisplacement>1e-5f||ccdSim.Ccd.TotalHits!=0||ccdSim.P.Where((v,i)=>ccdSim.W[i]==0&&v!=ccdSim.Rest[i]).Any())throw new Exception("CCD solver equilibrium");
Console.WriteLine("PASS swept particle/capsule CCD, moving proxy, misses, overlap, bounded correction, pins and reset");

var renderClip=new ClothRenderClip(new[]{0,1,2},new[]{false,true,true});
var renderBaseline=new[]{Vector3.Zero,Vector3.UnitX,Vector3.UnitY};
var renderSkin=(Vector3[])renderBaseline.Clone();
var renderSolved=renderSkin.Select(v=>v+new Vector3(.1f,0,0)).ToArray();
renderClip.Add(0,renderBaseline,renderSkin,renderSolved,new[]{0,1,2},Quaternion.Identity);
renderClip.Add(.05f,renderBaseline,renderSkin,renderSolved,new[]{0,1,2},Quaternion.Identity);
using var renderBytes=new MemoryStream();renderClip.Write(renderBytes);renderBytes.Position=0;
using var renderReader=new BinaryReader(renderBytes);
if(renderReader.ReadUInt32()!=0x314C4343||renderReader.ReadInt32()!=3||renderReader.ReadInt32()!=3||renderReader.ReadInt32()!=2)throw new Exception("C1 packet header");
renderBytes.Position=16+6+3+4+36;
if(renderReader.ReadSingle()!=0||renderReader.ReadSingle()!=0||renderReader.ReadSingle()!=0||
   MathF.Abs(renderReader.ReadSingle()-1.1f)>1e-6f)throw new Exception("C1 protected and mapped vertex");
if(renderBytes.Length!=16+6+3+2*(4+72))throw new Exception("C1 packet length");
Console.WriteLine("PASS C1 render clip topology, exact protected vertex and mapped displacement");

var c2Game="chara/equipment/e6119/model/c0201e6119_dwn.mdl";
var c2Actual=@"C:\Mods\Skirt\model.mdl";
var c2Resources=new Dictionary<string,HashSet<string>>{{c2Actual,new(){c2Game}},{@"C:\Mods\Other.mdl",new(){"other"}}};
var c2Found=RenderSourceEvidence.FindActualPaths(c2Resources,c2Game);
if(c2Found.Length!=1||!RenderSourceEvidence.IsLocalMdl(c2Actual)||RenderSourceEvidence.IsLocalMdl(@"\\server\share\a.mdl")||RenderSourceEvidence.IsLocalMdl(@"\\?\C:\a.mdl")||RenderSourceEvidence.IsLocalMdl(@"C:\a.mdl:stream.mdl"))throw new Exception("C2 path validation");
if(RenderSourceEvidence.Verdict(c2Actual,c2Found,true,256)!="Source evidence agrees; GPU binding unverified"||
RenderSourceEvidence.Verdict(c2Actual,c2Found,false,256)!="Preview differs from resolved file"||
RenderSourceEvidence.Verdict(c2Actual,c2Found,true,255)!="File equal; live metadata unverified or different"||
RenderSourceEvidence.Verdict(c2Actual,[],true,256)!="Loaded path not reported"||
RenderSourceEvidence.Verdict("other",c2Found,true,256)!="Collection and loaded paths differ")throw new Exception("C2 evidence classification");
Console.WriteLine("PASS C2 resource path association and conservative evidence verdict");

// ---- P1: actual body skin surface collision ----
(Vector3[] Points,int[] Indices) Tube(Func<float,float,Vector3> at,int around,int along,bool reverse){
    var pts=new List<Vector3>();var idx=new List<int>();
    for(int j=0;j<along;j++)for(int i=0;i<around;i++)pts.Add(at(2*MathF.PI*i/around,(float)j/(along-1)));
    for(int j=0;j+1<along;j++)for(int i=0;i<around;i++){
        int a=j*around+i,b=j*around+(i+1)%around,c=a+around,d=b+around;
        if(reverse){idx.AddRange([a,c,b,b,c,d]);}else{idx.AddRange([a,b,c,b,d,c]);}
    }
    return (pts.ToArray(),idx.ToArray());
}
{
    var cp=BodySurface.ClosestPoint(new(.2f,.2f,1),Vector3.Zero,Vector3.UnitX,Vector3.UnitY,out var bary,out int region);
    if(region!=0||Vector3.Distance(cp,new(.2f,.2f,0))>1e-6f||MathF.Abs(bary.X-.6f)>1e-5f)throw new Exception("closest point interior");
    BodySurface.ClosestPoint(new(2,-1,0),Vector3.Zero,Vector3.UnitX,Vector3.UnitY,out _,out region);
    if(region!=2)throw new Exception("closest point vertex region");
    BodySurface.ClosestPoint(new(.5f,-1,0),Vector3.Zero,Vector3.UnitX,Vector3.UnitY,out _,out region);
    if(region!=4)throw new Exception("closest point edge region");
}
foreach(bool reverse in new[]{false,true}){
    const float r=.08f;
    var tube=Tube((a,t)=>new(r*MathF.Cos(a),-.4f+.4f*t,r*MathF.Sin(a)),32,12,reverse);
    var surface=new BodySurface(tube.Points,tube.Indices);
    if(surface.BoundaryEdges!=64)throw new Exception("tube boundary edges");
    if(!surface.Query(new(.1f,-.2f,0),.04f,out _,out float outsideSigned)||MathF.Abs(outsideSigned-.02f)>.002f)throw new Exception($"outside sign (reverse {reverse}): {outsideSigned}");
    if(!surface.Query(new(.07f,-.2f,0),.04f,out _,out float inside)||MathF.Abs(inside+.01f)>.002f)throw new Exception($"inside sign (reverse {reverse}): {inside}");
    var particles=new[]{new Vector3(.07f,-.2f,0),new Vector3(0,-.2f,.02f),new Vector3(.12f,-.2f,0),new Vector3(.07f,.01f,0)};
    var original=(Vector3[])particles.Clone();var weights=new[]{1f,1f,1f,1f};
    surface.Detect(particles,weights,.03f);
    for(int it=0;it<4;it++)surface.Project(particles,weights,null,.003f,.03f,.02f);
    float radial=new Vector2(particles[0].X,particles[0].Z).Length();
    if(radial<r+.0025f||radial>r+.0035f)throw new Exception($"shallow penetration not resolved: {radial}");
    if(particles[1]!=original[1])throw new Exception("deep particle must be left to the capsule core");
    if(particles[2]!=original[2])throw new Exception("outside particle moved");
    if(particles[3]!=original[3])throw new Exception("open skin edge pushed a particle");
    // Authored clipping: the animated target itself sits 6 mm inside, so the
    // particle may stay there but not sink further.
    var authored=new[]{new Vector3(.074f,-.2f,0),new Vector3(.068f,-.2f,0)};
    var authoredTargets=new[]{new Vector3(.074f,-.2f,0),new Vector3(.074f,-.2f,0)};
    surface.Detect(authored,[1f,1f],.03f,authoredTargets);
    for(int it=0;it<4;it++)surface.Project(authored,[1f,1f],null,.003f,.03f,.02f);
    if(surface.AuthoredOverlap!=2||MathF.Abs(new Vector2(authored[0].X,authored[0].Z).Length()-.074f)>1e-4f||
       MathF.Abs(new Vector2(authored[1].X,authored[1].Z).Length()-.074f)>.0005f)throw new Exception("authored skin overlap tolerance");
    var fit=BodySurface.FitRadius(tube.Points,Enumerable.Range(0,tube.Points.Length),new BodyCapsule(new(0,-.4f,0),Vector3.Zero,.05f));
    if(MathF.Abs(fit-r)>.002f)throw new Exception("fit radius");
}
{
    // A hanging cloth panel starts 2 cm inside a horizontal leg; the skin
    // collider must lift it out and keep it outside while it settles.
    const int cols=13,rows=13;var pts=new List<Vector3>();var idx=new List<int>();
    for(int j=0;j<rows;j++)for(int i=0;i<cols;i++)pts.Add(new(-.15f+.3f*i/(cols-1),-.3f*j/(rows-1),0));
    for(int j=0;j+1<rows;j++)for(int i=0;i+1<cols;i++){int a=j*cols+i;idx.AddRange([a,a+1,a+cols,a+1,a+cols+1,a+cols]);}
    var panel=new GarmentXpbd(pts.ToArray(),idx.ToArray(),Enumerable.Repeat(true,pts.Count).ToArray(),.1f);
    const float r=.05f;var center=new Vector3(0,-.2f,.03f);
    var leg=Tube((a,t)=>center+new Vector3(-.3f+.6f*t,r*MathF.Cos(a),r*MathF.Sin(a)),32,16,false);
    var skin=new BodySurface(leg.Points,leg.Indices);
    var settings=new ClothSettings{Body=true,Self=false,Iterations=10};
    int Inside()=>panel.P.Where((p,i)=>panel.W[i]>0&&MathF.Abs(p.X)<.25f&&new Vector2(p.Y-center.Y,p.Z-center.Z).Length()<r-.004f).Count();
    if(Inside()==0)throw new Exception("panel test must start penetrating");
    for(int k=0;k<120;k++)panel.Step(dt,settings,Vector3.Zero,Quaternion.Identity,bodySurface:skin);
    if(Inside()!=0||panel.BodySurfaceResidual!=0||panel.P.Any(p=>!float.IsFinite(p.LengthSquared())))
        throw new Exception($"skin contact residual: inside {Inside()}, residual {panel.BodySurfaceResidual}, depth {panel.BodySurfaceDepth}");
    var off=new ClothSettings{Body=false,Self=false,Iterations=10};
    var control=new GarmentXpbd(pts.ToArray(),idx.ToArray(),Enumerable.Repeat(true,pts.Count).ToArray(),.1f);
    for(int k=0;k<5;k++)control.Step(dt,off,Vector3.Zero,Quaternion.Identity,bodySurface:skin);
    if(control.BodySurfaceContacts!=0)throw new Exception("body surface must follow the Body switch");
}
{
    var reference=new[]{new GarmentSkinning.BonePose("j_kosi",-1,Vector3.Zero,Quaternion.Identity,Vector3.One),
        new GarmentSkinning.BonePose("j_asi_a_l",0,new(.1f,0,0),Quaternion.Identity,Vector3.One)};
    var current=new[]{reference[0] with{Position=new(0,1,0)},reference[1] with{Position=new(.1f,1,0)}};// model-space pose
    var palette=new[]{"j_asi_a_l","iv_shiri_l","j_kosi"};
    var w=new[]{new[]{new GarmentSkinning.Influence(0,.5f),new GarmentSkinning.Influence(1,.5f)},
        new[]{new GarmentSkinning.Influence(1,1f)},new[]{new GarmentSkinning.Influence(2,1f)}};
    var valid=new bool[3];
    var skinned=GarmentSkinning.SkinTolerant([new(.1f,0,0),new(.2f,0,0),new(0,0,0)],w,palette,reference,current,valid,out int missing);
    if(missing!=1||!valid[0]||valid[1]||!valid[2]||Vector3.Distance(skinned[0],new(.1f,1,0))>1e-5f||Vector3.Distance(skinned[2],new(0,1,0))>1e-5f)
        throw new Exception("tolerant body skinning");
    var merged=BodySurfaceSource.Merge([
        ([Vector3.Zero,Vector3.UnitX,Vector3.UnitY],[0,1,2],[[new(0,1f)],[new(0,1f)],[new(0,1f)]],["j_asi_a_l"]),
        ([Vector3.Zero,Vector3.UnitX,Vector3.UnitZ],[0,1,2],[[new(0,1f)],[new(0,1f)],[new(0,1f)]],["j_ude_a_l"])],"test");
    var lower=merged.LowerBody();
    if(merged.Palette.Length!=2||merged.Indices[3]!=3||lower.FaceCount!=1||lower.Points.Length!=3||lower.Points[2]!=Vector3.UnitY)throw new Exception("body source merge/lower body filter");
    if(!BodySurfaceSource.IsLowerBodyBone("iv_shiri_l")||BodySurfaceSource.IsLowerBodyBone("iv_mune_l")||BodySurfaceSource.IsLowerBodyBone("j_ude_a_l"))throw new Exception("lower body bone names");
    var timeline=new GarmentPoseTimeline();
    timeline.Add(new(0,Vector3.Zero,Quaternion.Identity,Quaternion.Identity,[],[],[],Body:[Vector3.Zero],BodyValid:[true]));
    timeline.Add(new(.1,Vector3.Zero,Quaternion.Identity,Quaternion.Identity,[],[],[],Body:[Vector3.UnitY],BodyValid:[true]));
    var mid=timeline.Evaluate(.05);
    if(mid.Body==null||Vector3.Distance(mid.Body[0],new(0,.5f,0))>1e-5f||mid.BodyValid?[0]!=true)throw new Exception("timeline body blend");
}
Console.WriteLine("PASS body skin surface: orientation vote, signed band, open edges, panel contact, tolerant skinning, lower-body filter, radius fit, timeline");
{
    // Cost check at skin-mesh density: ~10k faces, 3k particles hugging the leg.
    var dense=Tube((a,t)=>new(.08f*MathF.Cos(a),-.6f+.6f*t,.08f*MathF.Sin(a)),96,56,false);
    var skin=new BodySurface(dense.Points,dense.Indices);
    var rng=new Random(1);
    var ps=Enumerable.Range(0,3000).Select(_=>{float a=(float)(rng.NextDouble()*2*Math.PI),rr=.07f+(float)rng.NextDouble()*.04f;return new Vector3(rr*MathF.Cos(a),-.55f+.5f*(float)rng.NextDouble(),rr*MathF.Sin(a));}).ToArray();
    var ws=Enumerable.Repeat(1f,ps.Length).ToArray();
    double tu=0,td=0,tp=0;
    for(int step=0;step<23;step++){
        long t0=System.Diagnostics.Stopwatch.GetTimestamp();
        skin.Update(dense.Points,null,.045f);
        long t1=System.Diagnostics.Stopwatch.GetTimestamp();
        skin.Detect(ps,ws,.03f);
        long t2=System.Diagnostics.Stopwatch.GetTimestamp();
        for(int it=0;it<12;it++)skin.Project(ps,ws,null,.003f,.03f,.02f);
        long t3=System.Diagnostics.Stopwatch.GetTimestamp();
        if(step<3)continue;
        tu+=System.Diagnostics.Stopwatch.GetElapsedTime(t0,t1).TotalMilliseconds/20;
        td+=System.Diagnostics.Stopwatch.GetElapsedTime(t1,t2).TotalMilliseconds/20;
        tp+=System.Diagnostics.Stopwatch.GetElapsedTime(t2,t3).TotalMilliseconds/20;
    }
    double ms=tu+td+tp;
    if(ps.Any(p=>new Vector2(p.X,p.Z).Length()<.08f+.0025f-1e-4f&&new Vector2(p.X,p.Z).Length()>.08f-.03f))throw new Exception("dense skin left particles inside");
    Console.WriteLine($"PASS dense skin contact: {skin.FaceCount} faces, {ps.Length} particles, {ms:F2} ms per solver step (update {tu:F2} + detect {td:F2} + 12 iterations {tp:F2})");
}
{
    // UV seam: duplicated vertices at the same positions must not count as an open edge.
    const int around=24,along=8;var pts=new List<Vector3>();var idx=new List<int>();
    for(int j=0;j<along;j++)for(int i=0;i<=around;i++){float a=2*MathF.PI*i/around;pts.Add(new(.08f*MathF.Cos(a),-.4f+.4f*j/(along-1),.08f*MathF.Sin(a)));}
    int W=around+1;
    for(int j=0;j+1<along;j++)for(int i=0;i<around;i++){int a=j*W+i,b=a+1,c=a+W,d=b+W;idx.AddRange([a,b,c,b,d,c]);}
    var seamed=new BodySurface(pts.ToArray(),idx.ToArray());
    if(seamed.BoundaryEdges!=2*around)throw new Exception($"seam counted as open edge: {seamed.BoundaryEdges}");
    var seamParticle=new[]{new Vector3(.07f,-.2f,0)};// right on the seam (angle 0)
    seamed.Detect(seamParticle,[1f],.03f);seamed.Project(seamParticle,[1f],null,.003f,.03f,.02f);
    if(new Vector2(seamParticle[0].X,seamParticle[0].Z).Length()<.082f)throw new Exception("particle on UV seam not resolved");
    Console.WriteLine("PASS body skin UV seam is not an opening");
}
{
    // 0.5.26 stability options.
    const int cols=11,rows=11;var pts=new List<Vector3>();var idx=new List<int>();
    for(int j=0;j<rows;j++)for(int i=0;i<cols;i++)pts.Add(new(-.125f+.25f*i/(cols-1),-.25f*j/(rows-1),0));
    for(int j=0;j+1<rows;j++)for(int i=0;i+1<cols;i++){int a=j*cols+i;idx.AddRange([a,a+1,a+cols,a+1,a+cols+1,a+cols]);}
    GarmentXpbd Panel()=>new(pts.ToArray(),idx.ToArray(),Enumerable.Repeat(true,pts.Count).ToArray(),.1f);
    var settings=new ClothSettings{Body=false,Self=false,Iterations=8};
    // Target teleport: without SoftLimits the torn panel stops the solver;
    // with it the free cloth moves along and keeps running.
    var hard=Panel();var targets=(Vector3[])hard.Rest.Clone();
    for(int k=0;k<20;k++)hard.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:targets);
    var moved=targets.Select(v=>v+new Vector3(.5f,0,0)).ToArray();
    var far=targets.Select(v=>v+new Vector3(5,0,0)).ToArray();
    hard.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:moved);
    float hardStretch=hard.MaxStretchRatio;// control: the panel is torn by the teleport
    var soft=Panel();soft.SoftLimits=true;
    for(int k=0;k<20;k++)soft.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:targets);
    var before=soft.P.Select(p=>p.X).ToArray();
    soft.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:moved);
    float meanShift=soft.P.Select((p,i)=>p.X-before[i]).Average();
    if(soft.TargetJumps!=1||soft.SoftRecoveries!=0||MathF.Abs(meanShift-.5f)>.03f||soft.MaxStretchRatio>1.5f)
        throw new Exception($"target jump follow: jumps {soft.TargetJumps}, shift {meanShift}, stretch {soft.MaxStretchRatio}");
    if(!(hardStretch>soft.MaxStretchRatio+.2f))throw new Exception($"control should stretch more than follow: {hardStretch} vs {soft.MaxStretchRatio}");
    for(int k=0;k<20;k++)soft.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:moved);
    // With jump handling disabled, the same tear recovers in place instead of throwing.
    var recover=Panel();recover.SoftLimits=true;recover.JumpThreshold=1000;
    for(int k=0;k<20;k++)recover.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:targets);
    var hardFar=Panel();for(int k=0;k<20;k++)hardFar.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:targets);
    bool threw=false;try{hardFar.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:far);}catch(InvalidOperationException){threw=true;}
    recover.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:far);
    if(threw!=(recover.SoftRecoveries==1)||recover.P.Any(p=>!float.IsFinite(p.X)))throw new Exception($"in-place recovery: hard threw {threw}, soft recoveries {recover.SoftRecoveries}");
    if(!threw)throw new Exception("control: a 5 m teleport should trip the hard limit");
    for(int k=0;k<5;k++)recover.Step(dt,settings,Vector3.Zero,Quaternion.Identity,targets:far);
    // Depenetration cap: a 2 cm push-out must not leave metres per second of bounce.
    const float r=.05f;var center=new Vector3(0,-.15f,.03f);
    var leg=Tube((a,t)=>center+new Vector3(-.3f+.6f*t,r*MathF.Cos(a),r*MathF.Sin(a)),32,16,false);
    var body=new ClothSettings{Body=true,Self=false,Iterations=8};
    float MaxSpeed(float cap){
        var panel=Panel();panel.MaxDepenetrationSpeed=cap;var skin=new BodySurface(leg.Points,leg.Indices);
        panel.Step(dt,body,Vector3.Zero,Quaternion.Identity,bodySurface:skin);
        return panel.V.Where((v,i)=>panel.W[i]>0).Max(v=>v.Length());
    }
    float uncapped=MaxSpeed(0),capped=MaxSpeed(.3f);
    // Neighbours dragged by stretch constraints keep some speed; contacts lose the push impulse.
    if(!(uncapped>1f)||!(capped<uncapped*.5f))throw new Exception($"depenetration cap: uncapped {uncapped}, capped {capped}");
    Console.WriteLine($"PASS stability options: teleport follow, in-place recovery, depenetration cap ({uncapped:F2} -> {capped:F2} m/s)");
}
{
    // 0.5.27 cloth feel options.
    if(GarmentFeel.Inversion(Quaternion.Identity)!=0||MathF.Abs(GarmentFeel.Inversion(Quaternion.CreateFromAxisAngle(Vector3.UnitZ,MathF.PI))-1)>1e-5f)throw new Exception("inversion factor");
    if(!(GarmentFeel.BendCompliance(1)<GarmentFeel.BendCompliance(.5f)&&GarmentFeel.BendCompliance(.5f)<GarmentFeel.BendCompliance(0)))throw new Exception("bend remap monotonic");
    const int cols=9,rows=13;var pts=new List<Vector3>();var idx=new List<int>();
    for(int j=0;j<rows;j++)for(int i=0;i<cols;i++)pts.Add(new(-.1f+.2f*i/(cols-1),-.3f*j/(rows-1),0));
    for(int j=0;j+1<rows;j++)for(int i=0;i+1<cols;i++){int a=j*cols+i;idx.AddRange([a,a+1,a+cols,a+1,a+cols+1,a+cols]);}
    GarmentXpbd Panel(GarmentFeel? feel){var p=new GarmentXpbd(pts.ToArray(),idx.ToArray(),Enumerable.Repeat(true,pts.Count).ToArray(),.08f);p.Feel=feel;return p;}
    GarmentFeel Only(Action<GarmentFeel> set){var f=new GarmentFeel{GravityAwareGuide=false,RestLengthStretch=false,CompressionSoft=false,RemapBend=false,Tether=false};set(f);return f;}
    // Tether: when the waist is yanked up fast, the hem may not trail further
    // behind than the fabric length allows (few iterations cannot propagate it).
    var heavy=new ClothSettings{Body=false,Self=false,Gravity=9.8f,Stretch=.5f,Iterations=3};
    float Sag(GarmentFeel? feel){
        var p=Panel(feel);p.SoftLimits=true;var targets=(Vector3[])p.Rest.Clone();
        for(int k=0;k<60;k++)p.Step(dt,heavy,Vector3.Zero,Quaternion.Identity,targets:targets);
        float lift=0;
        for(int k=0;k<24;k++){lift+=.03f;p.Step(dt,heavy,new Vector3(0,lift,0),Quaternion.Identity,targets:targets);}
        return lift-p.P.Min(v=>v.Y);
    }
    float loose=Sag(null),tethered=Sag(Only(f=>f.Tether=true));
    if(!(tethered<.3f*1.1f+.02f)||!(loose>tethered+.01f))throw new Exception($"tether: loose {loose}, tethered {tethered}");
    // Compression: a squashed panel stays wrinkled-narrow instead of springing back.
    var calm=new ClothSettings{Body=false,Self=false,Gravity=0,Stretch=.95f,Bend=0,Iterations=8};
    float Width(GarmentFeel? feel){
        var p=Panel(feel);for(int i=0;i<p.P.Length;i++)if(p.W[i]>0)p.P[i]=p.Prev[i]=new(p.P[i].X*.6f,p.P[i].Y,p.P[i].Z);
        p.Step(dt,calm,Vector3.Zero,Quaternion.Identity);
        var bottom=p.P.Where(v=>v.Y<-.29f).ToArray();return bottom.Max(v=>v.X)-bottom.Min(v=>v.X);
    }
    float rigid=Width(null),soft=Width(Only(f=>f.CompressionSoft=true));
    if(!(soft<rigid-.01f))throw new Exception($"compression soft: rigid {rigid}, soft {soft}");
    // Gravity-aware guide: upside down, the hem is released and falls further.
    // Tilted 25° off vertical so gravity has a component across the fabric (a perfectly
    // vertical inverted sheet is a column that cannot buckle).
    var inverted=Quaternion.CreateFromAxisAngle(Vector3.UnitX,.44f)*Quaternion.CreateFromAxisAngle(Vector3.UnitZ,MathF.PI);
    var feelSettings=new ClothSettings{Body=false,Self=false,Gravity=9.8f,Stretch=.95f,Bend=.3f,Iterations=8,Damping=5};
    float HemY(GarmentFeel? feel){
        var p=Panel(feel);var targets=(Vector3[])p.Rest.Clone();
        var guide=new GarmentAnimationGuide{Regional=true,Follow=.35f,NearAnchor=1,Hem=.1f,SoftDistance=.2f};
        p.Reset(Vector3.Zero,inverted,targets);
        for(int k=0;k<240;k++)p.Step(dt,feelSettings,Vector3.Zero,inverted,targets:targets,guide:guide);
        return p.P.Where((v,i)=>p.W[i]>0&&p.AnchorDistance[i]>.9f).Average(v=>v.Y);
    }
    float held=HemY(null),released=HemY(Only(f=>f.GravityAwareGuide=true));
    if(!(released<held-.02f))throw new Exception($"gravity-aware guide: held {held}, released {released}");
    // All options together stay finite and pinned at the waist.
    var all=Panel(new GarmentFeel());var t2=(Vector3[])all.Rest.Clone();var g2=new GarmentAnimationGuide{Regional=true,PosedLengths=true,Follow=.35f};
    for(int k=0;k<120;k++)all.Step(dt,feelSettings,Vector3.Zero,Quaternion.Identity,targets:t2,guide:g2,angularBend:k>60);
    if(all.P.Any(v=>!float.IsFinite(v.LengthSquared())))throw new Exception("feel options finite");
    Console.WriteLine($"PASS cloth feel: tether sag {loose:F3}->{tethered:F3} m, compression width {rigid:F3}->{soft:F3} m, inverted hem {held:F3}->{released:F3} m");
}
{
    // 0.5.28: rest-length stretch never makes an edge shorter than the skinned
    // edge (that pulled the cloth taut through the leg in folded poses).
    const int cols=7,rows=9;var pts=new List<Vector3>();var idx=new List<int>();
    for(int j=0;j<rows;j++)for(int i=0;i<cols;i++)pts.Add(new(-.06f+.12f*i/(cols-1),-.24f*j/(rows-1),0));
    for(int j=0;j+1<rows;j++)for(int i=0;i+1<cols;i++){int a=j*cols+i;idx.AddRange([a,a+1,a+cols,a+1,a+cols+1,a+cols]);}
    float Hem(bool restLength){
        var p=new GarmentXpbd(pts.ToArray(),idx.ToArray(),Enumerable.Repeat(true,pts.Count).ToArray(),.1f);
        p.Feel=new GarmentFeel{GravityAwareGuide=false,RestLengthStretch=restLength,CompressionSoft=false,RemapBend=false,Tether=false};
        var stretched=p.Rest.Select(v=>new Vector3(v.X,v.Y*1.3f,v.Z)).ToArray();// skin stretches the panel 30% downward
        var guide=new GarmentAnimationGuide{Regional=true,PosedLengths=true,Follow=0,NearAnchor=0,Hem=0};
        var s=new ClothSettings{Body=false,Self=false,Gravity=0,Stretch=.95f,Iterations=8};
        p.Reset(Vector3.Zero,Quaternion.Identity,stretched);
        for(int k=0;k<120;k++)p.Step(dt,s,Vector3.Zero,Quaternion.Identity,targets:stretched,guide:guide);
        return p.P.Where((v,i)=>p.W[i]>0).Min(v=>v.Y);
    }
    float skinned=Hem(false),real=Hem(true);
    if(MathF.Abs(real-skinned)>.01f)throw new Exception($"rest length must not shorten a skin-stretched panel: skinned {skinned}, rest {real}");
    Console.WriteLine($"PASS rest-length stretch keeps skin-stretched length ({skinned:F3} vs {real:F3} m)");
}
{
    // 0.5.29: cloth trapped deeper than the contact band walks back out
    // toward its (outside) animated target; authored-inside targets stay.
    const float r=.08f;
    var leg=Tube((a,t)=>new(r*MathF.Cos(a),-.4f+.4f*t,r*MathF.Sin(a)),32,12,false);
    var skin=new BodySurface(leg.Points,leg.Indices);
    var p=new[]{new Vector3(.02f,-.2f,0),new Vector3(0,-.2f,.02f)};var prev=(Vector3[])p.Clone();var w=new[]{1f,1f};
    var targets=new[]{new Vector3(.1f,-.2f,0),new Vector3(0,-.2f,.03f)};// second target is itself inside (authored)
    for(int step=0;step<12;step++){
        skin.Detect(p,w,.03f,targets);skin.Untrap(p,prev,w,targets,.03f,.02f);skin.Detect(p,w,.03f,targets);
        for(int it=0;it<6;it++)skin.Project(p,w,null,.003f,.03f,.02f);
    }
    if(new Vector2(p[0].X,p[0].Z).Length()<r)throw new Exception($"trapped particle not recovered: {p[0]}");
    if(Vector3.Distance(p[1],new Vector3(0,-.2f,.02f))>1e-5f)throw new Exception("authored-inside particle must not be moved");
    if(p[0]!=prev[0]&&Vector3.Distance(p[0]-prev[0],Vector3.Zero)>.03f)throw new Exception("untrap must not inject velocity");
    Console.WriteLine("PASS trapped cloth walks back out of the skin");
}
{
    // 0.5.30: only bind-pose overlap is tolerated; a target that sinks into
    // the hips in a bent pose no longer lets the cloth follow it inside.
    const float r=.08f;
    var leg=Tube((a,t)=>new(r*MathF.Cos(a),-.4f+.4f*t,r*MathF.Sin(a)),32,12,false);
    var skin=new BodySurface(leg.Points,leg.Indices);
    var rest=BodySurface.RestOverlapFor(skin,[new Vector3(.074f,-.2f,0),new Vector3(.1f,-.2f,0)],.03f);
    if(MathF.Abs(rest[0]+.006f)>.0005f||!float.IsPositiveInfinity(rest[1]))throw new Exception($"rest overlap: {rest[0]} {rest[1]}");
    float Settle(float[]? overlap){
        var p=new[]{new Vector3(.068f,-.2f,0)};var target=new[]{new Vector3(.06f,-.2f,0)};// target sunk 2 cm
        skin.RestOverlap=overlap;skin.Detect(p,[1f],.03f,target);
        for(int it=0;it<6;it++)skin.Project(p,[1f],null,.003f,.03f,.02f);
        skin.RestOverlap=null;return new Vector2(p[0].X,p[0].Z).Length();
    }
    float clear=Settle([float.PositiveInfinity]),authored=Settle([-.006f]),legacy=Settle(null);
    if(MathF.Abs(clear-.083f)>.0005f||MathF.Abs(authored-.074f)>.0005f||legacy>.0685f)throw new Exception($"rest-pose tolerance: clear {clear}, authored {authored}, legacy {legacy}");
    Console.WriteLine($"PASS bind-pose overlap tolerance (clear {clear:F3}, authored {authored:F3}, pose-target legacy {legacy:F3})");
}
{
    // 0.5.31: pins from skirt-bone weights instead of the top height band.
    const int cols=7,rows=9;var pts=new List<Vector3>();var idx=new List<int>();
    for(int j=0;j<rows;j++)for(int i=0;i<cols;i++)pts.Add(new(-.06f+.12f*i/(cols-1),-.24f*j/(rows-1),0));
    for(int j=0;j+1<rows;j++)for(int i=0;i+1<cols;i++){int a=j*cols+i;idx.AddRange([a,a+1,a+cols,a+1,a+cols+1,a+cols]);}
    var palette=new[]{"j_kosi","j_sk_f_a_l"};
    // Rows 0-1 waist (j_kosi), row 2 blended 50/50, rows 3+ skirt bone.
    var weights=pts.Select((p,i)=>{int row=i/cols;return row<2?new[]{new GarmentSkinning.Influence(0,1f)}:row==2?new[]{new GarmentSkinning.Influence(0,.5f),new GarmentSkinning.Influence(1,.5f)}:new[]{new GarmentSkinning.Influence(1,1f)};}).ToArray();
    var pins=SkirtFit.WeightPins(palette,weights);
    if(pins==null||pins.Count(x=>x)!=2*cols)throw new Exception("weight pins: waist rows only");
    var g=new GarmentXpbd(pts.ToArray(),idx.ToArray(),Enumerable.Repeat(true,pts.Count).ToArray(),.5f,true,pins);
    if(!g.PinsFromOverride||g.PinnedCount!=2*cols)throw new Exception($"pin override: {g.PinnedCount}");
    if(SkirtFit.WeightPins(palette,pts.Select(_=>new[]{new GarmentSkinning.Influence(0,1f)}).ToArray())!=null)throw new Exception("all-pinned split must fall back");
    for(int k=0;k<30;k++)g.Step(dt,new ClothSettings{Body=false,Self=false},Vector3.Zero,Quaternion.Identity);
    if(g.P.Any(p=>!float.IsFinite(p.LengthSquared())))throw new Exception("weight-pinned panel finite");
    Console.WriteLine("PASS skirt-bone weight pins");
}
{
    // 0.5.32: cached self-contact pairs match the per-iteration hash.
    const int cols=15,rows=15;var pts=new List<Vector3>();var idx=new List<int>();
    for(int j=0;j<rows;j++)for(int i=0;i<cols;i++)pts.Add(new(-.14f+.28f*i/(cols-1),-.28f*j/(rows-1),0));
    for(int j=0;j+1<rows;j++)for(int i=0;i+1<cols;i++){int a=j*cols+i;idx.AddRange([a,a+1,a+cols,a+1,a+cols+1,a+cols]);}
    var s=new ClothSettings{Body=false,Self=true,Gravity=9.8f,Bend=.2f,Iterations=8};
    float MinGap(bool cached,out double ms,out int pairs){
        var p=new GarmentXpbd(pts.ToArray(),idx.ToArray(),Enumerable.Repeat(true,pts.Count).ToArray(),.07f){CachedSelfContacts=cached};
        // Fold the lower half up against the upper half so it rests on itself.
        for(int i=0;i<p.P.Length;i++)if(p.W[i]>0&&p.P[i].Y<-.14f){var v=p.P[i];p.P[i]=p.Prev[i]=new(v.X,-.28f-v.Y,.003f);}
        var watch=System.Diagnostics.Stopwatch.StartNew();
        for(int k=0;k<60;k++)p.Step(dt,s,Vector3.Zero,Quaternion.Identity);
        ms=watch.Elapsed.TotalMilliseconds/60;pairs=p.SelfPairs;
        float min=float.MaxValue;
        for(int i=0;i<p.P.Length;i++)for(int j=i+1;j<p.P.Length;j++)
            if(Vector3.Distance(p.Rest[i],p.Rest[j])>.03f)min=Math.Min(min,Vector3.Distance(p.P[i],p.P[j]));
        return min;
    }
    float legacy=MinGap(false,out double legacyMs,out _),cachedGap=MinGap(true,out double cachedMs,out int pairs);
    if(!(cachedGap>.0025f)||!(legacy>.0025f)||pairs==0)throw new Exception($"cached self contact: legacy {legacy}, cached {cachedGap}, pairs {pairs}");
    Console.WriteLine($"PASS cached self contact: min gap {legacy*1000:F1}/{cachedGap*1000:F1} mm, {legacyMs:F2} -> {cachedMs:F2} ms per step, {pairs} pairs");
}
{
    // 0.5.34 (P2): automatic cloth / leg-skin / shorts split from skin weights.
    var palette=new[]{"j_kosi","j_sk_f_a_l","j_asi_a_l","j_asi_a_r"};
    var pts=new List<Vector3>();var idx=new List<int>();var ws=new List<GarmentSkinning.Influence[]>();
    void Ring(float radius,float top,int rows,Func<int,GarmentSkinning.Influence[]> weight,float xOffset=0){
        int start=pts.Count;const int around=16;
        for(int j=0;j<rows;j++)for(int i=0;i<around;i++){float a=2*MathF.PI*i/around;pts.Add(new(xOffset+radius*MathF.Cos(a),top-.04f*j,radius*MathF.Sin(a)));ws.Add(weight(j));}
        for(int j=0;j+1<rows;j++)for(int i=0;i<around;i++){int a=start+j*around+i,b=start+j*around+(i+1)%around;idx.AddRange([a,b,a+around,b,b+around,a+around]);}
    }
    // Skirt: waistband row on j_kosi, the rest on a skirt bone.
    Ring(.16f,0,8,j=>j==0?[new(0,1f)]:[new(0,.2f),new(1,.8f)]);
    int skirtFaces=idx.Count/3;
    // Safety shorts (separate island): hip + legs.
    Ring(.11f,-.02f,4,j=>[new(0,.5f),new(2,.5f)]);
    int shortsFaces=idx.Count/3-skirtFaces;
    // Leg skin below (separate island): pure thigh.
    Ring(.06f,-.2f,5,j=>[new(2,1f)],.07f);
    var r=GarmentSegmentation.Classify(pts.ToArray(),idx.ToArray(),ws.ToArray(),palette);
    bool clothOk=Enumerable.Range(0,skirtFaces).All(f=>r.Cloth[f]&&!r.Body[f]);
    bool shortsOk=Enumerable.Range(skirtFaces,shortsFaces).All(f=>r.Body[f]&&!r.Cloth[f]);
    bool legOk=Enumerable.Range(skirtFaces+shortsFaces,idx.Count/3-skirtFaces-shortsFaces).All(f=>r.Body[f]&&!r.Cloth[f]);
    if(!r.HasSkirtBones||!clothOk||!shortsOk||!legOk||r.Islands!=3)throw new Exception($"segmentation: {r.Summary} cloth {clothOk} shorts {shortsOk} leg {legOk}");
    var none=GarmentSegmentation.Classify(pts.ToArray(),idx.ToArray(),ws.Select(_=>new[]{new GarmentSkinning.Influence(0,1f)}).ToArray(),palette);
    if(none.HasSkirtBones||none.ClothFaces!=0)throw new Exception("no skirt bones must not select anything");
    var pins=SkirtFit.WeightPins(palette,ws.ToArray());
    if(pins==null||!pins[0]||pins[16])throw new Exception("waistband pinned, skirt body free");
    Console.WriteLine($"PASS automatic garment split: {r.Summary}");
}
{
    // 0.5.37: skin decoder handles 4-influence and 8-influence (UShort4 = 8 bytes) layouts.
    var vb=new byte[2*16];
    // vertex 0: weights 200,55 on bones 1,2 (4-byte layout at 0, indices at 4)
    vb[0]=200;vb[1]=55;vb[4]=1;vb[5]=2;
    vb[16]=255;vb[20]=3;
    var four=GarmentSkinning.DecodeElements(vb,2,[(0,16,8)],[(4,16,5)],4);
    if(four[0].Length!=2||MathF.Abs(four[0].First(x=>x.Bone==1).Weight-200/255f)>1e-4f||four[1][0].Bone!=3)throw new Exception("4-influence decode");
    var eight=new byte[16];
    for(int k=0;k<8;k++){eight[k]=k<5?(byte)51:(byte)0;eight[8+k]=(byte)k;}// five bones at 51 = 255
    var e8=GarmentSkinning.DecodeElements(eight,1,[(0,16,17)],[(8,16,17)],8);
    if(e8[0].Length!=5||e8[0].Any(x=>MathF.Abs(x.Weight-.2f)>1e-4f))throw new Exception("8-influence decode");
    bool threw=false;try{GarmentSkinning.DecodeElements(eight,1,[(0,16,17)],[(8,16,5)],8);}catch(ArgumentException){threw=true;}
    if(!threw)throw new Exception("weight/index width mismatch must be rejected");
    Console.WriteLine("PASS skin decoder: 4- and 8-influence layouts");
}
{
    // 0.5.39: shorts sewn to the skirt (one island) go to the collider.
    var palette=new[]{"j_kosi","j_sk_f_a_l","j_asi_a_l"};
    const int cols=16,rows=8;var pts=new List<Vector3>();var ws=new List<GarmentSkinning.Influence[]>();var idx=new List<int>();
    for(int j=0;j<rows;j++)for(int i=0;i<cols;i++){
        pts.Add(new(i*.02f,-j*.03f,0));
        ws.Add(j==0?[new(0,1f)]:i<8?[new(0,.2f),new(1,.8f)]:[new(0,.4f),new(2,.6f)]);
    }
    for(int j=0;j+1<rows;j++)for(int i=0;i+1<cols;i++){int a=j*cols+i;idx.AddRange([a,a+1,a+cols,a+1,a+cols+1,a+cols]);}
    var r=GarmentSegmentation.Classify(pts.ToArray(),idx.ToArray(),ws.ToArray(),palette);
    int Face(int j,int i,int k)=>2*(j*(cols-1)+i)+k;
    bool skirtOk=Enumerable.Range(0,rows-1).All(j=>Enumerable.Range(0,7).All(i=>r.Cloth[Face(j,i,0)]&&r.Cloth[Face(j,i,1)]));
    bool shortsOk=Enumerable.Range(1,rows-2).All(j=>Enumerable.Range(8,cols-9).All(i=>r.Body[Face(j,i,0)]&&r.Body[Face(j,i,1)]));
    if(r.Islands!=1||!skirtOk||!shortsOk)throw new Exception($"sewn shorts split: {r.Summary} skirt {skirtOk} shorts {shortsOk}");
    var strict=GarmentSegmentation.Classify(pts.ToArray(),idx.ToArray(),ws.ToArray(),palette,clothFace:.9f);
    if(strict.ClothFaces>=r.ClothFaces)throw new Exception("higher skirt threshold must select less");
    Console.WriteLine($"PASS sewn-on shorts split: {r.Summary}");
}
{
    // 0.5.41: a panel hinged at the waist and flared at the hem is reproduced
    // by the rigid (rotation) fit, but only halfway by translation-only.
    var palette=new[]{"j_kosi","j_sk_s_a_l"};
    var verts=new List<Vector3>();var weights=new List<GarmentSkinning.Influence[]>();var target=new List<Vector3>();
    for(int j=0;j<=10;j++)for(int i=0;i<5;i++){
        float y=-.04f*j,z=-.04f+.02f*i;verts.Add(new(.15f,y,z));
        weights.Add([new(1,1f)]);
        float angle=.4f;var swung=new Vector3(.15f+MathF.Sin(angle)*-y,MathF.Cos(angle)*y,z);// rotate about the head (0.15,0,0) around Z
        target.Add(swung-new Vector3(.15f,y,z));
    }
    var head=new Dictionary<string,Vector3>{["j_sk_s_a_l"]=new(.15f,0,0)};
    var rigid=SkirtFit.FitRigid(palette,weights.ToArray(),target.ToArray(),verts.ToArray(),head);
    var predicted=SkirtFit.Predict(palette,weights.ToArray(),verts.ToArray(),head,rigid);
    var moved=SkirtFit.Fit(palette,weights.ToArray(),target.ToArray());
    float rigidErr=target.Select((t,i)=>Vector3.Distance(t,predicted[i])).Max();
    float transErr=target.Select(t=>Vector3.Distance(t,moved["j_sk_s_a_l"])).Max();
    if(!(rigidErr<transErr*.5f))throw new Exception($"rigid fit should beat translation: rigid {rigidErr}, translation {transErr}");
    Console.WriteLine($"PASS rigid skirt-bone fit: hem error {transErr*1000:F0} mm -> {rigidErr*1000:F0} mm");
}
{
    // 0.5.42: vertex weights steer the rigid fit (collision-aware refit).
    var palette=new[]{"j_sk_f_a_l"};var head=new Dictionary<string,Vector3>{["j_sk_f_a_l"]=Vector3.Zero};
    var verts=new[]{new Vector3(0,-.2f,0),new Vector3(0,-.2f,.001f)};var ws=new[]{new[]{new GarmentSkinning.Influence(0,1f)},new[]{new GarmentSkinning.Influence(0,1f)}};
    var aim=new[]{new Vector3(.02f,0,0),new Vector3(.06f,0,0)};// two nearly coincident vertices disagree
    float Reach(float[]? w){var m=SkirtFit.FitRigid(palette,ws,aim,verts,head,.01f,1e4f,w);return SkirtFit.Predict(palette,ws,verts,head,m)[1].X;}
    float even=Reach(null),favoured=Reach([1f,8f]);
    if(!(favoured>even+.01f&&favoured>.05f))throw new Exception($"weighted fit: even {even}, favoured {favoured}");
    Console.WriteLine($"PASS weighted skirt fit: {even*1000:F0} -> {favoured*1000:F0} mm toward the prioritised vertex");
}
{
    // 0.5.46: GPU vertex patch round trip (Float3 and Half4), alignment, gpuFlareOut.
    if(GpuVertexPatch.Aligned(30888)!=30976||GpuVertexPatch.Aligned(10000)!=10112||!GpuVertexPatch.MatchesLod(19840,19840)||GpuVertexPatch.MatchesLod(30976,30000))
        throw new Exception("GPU buffer size alignment");
    var gpuPoints=new[]{new Vector3(.1f,0,0),new Vector3(-.1f,-.3f,0),new Vector3(0,-.3f,.1f)};
    foreach(int gpuType in new[]{2,14}){
        int gpuStride=gpuType==2?20:16,gpuOffset=4,gpuStart=8;
        var gpuBytes=new byte[gpuStart+gpuStride*gpuPoints.Length+64];Array.Fill(gpuBytes,(byte)0xAB);
        var gpuOriginal=(byte[])gpuBytes.Clone();
        var gpuMask=new[]{true,false,true};
        int gpuChanged=GpuVertexPatch.WritePositions(gpuBytes,gpuStart,gpuStride,gpuOffset,gpuType,gpuPoints,gpuMask);
        if(gpuChanged!=2)throw new Exception("GPU patch count");
        for(int gpuI=0;gpuI<gpuPoints.Length;gpuI++){
            if(!gpuMask[gpuI])continue;
            var gpuBack=GpuVertexPatch.ReadPosition(gpuBytes,gpuStart,gpuStride,gpuOffset,gpuType,gpuI);
            if(Vector3.Distance(gpuBack,gpuPoints[gpuI])>.001f)throw new Exception($"GPU patch round trip type {gpuType}: {gpuBack} vs {gpuPoints[gpuI]}");
        }
        // Untouched vertex and all non-position bytes stay identical.
        int gpuWidth=gpuType==2?4:2;
        for(int gpuB=0;gpuB<gpuBytes.Length;gpuB++){
            int gpuRel=gpuB-gpuStart,gpuV=gpuRel>=0?gpuRel/gpuStride:-1,gpuInside=gpuRel>=0?gpuRel%gpuStride:-1;
            bool gpuIsPos=gpuV>=0&&gpuV<gpuPoints.Length&&gpuMask[gpuV]&&gpuInside>=gpuOffset&&gpuInside<gpuOffset+3*gpuWidth;
            if(!gpuIsPos&&gpuBytes[gpuB]!=gpuOriginal[gpuB])throw new Exception($"GPU patch touched byte {gpuB} (type {gpuType})");
        }
        if(GpuVertexPatch.FirstMismatch(gpuOriginal,gpuOriginal.AsSpan(0,40))!=-1||GpuVertexPatch.FirstMismatch(gpuBytes,gpuOriginal)<0)throw new Exception("GPU mismatch check");
        bool gpuThrew=false;try{GpuVertexPatch.WritePositions(gpuBytes.AsSpan(0,30),gpuStart,gpuStride,gpuOffset,gpuType,gpuPoints);}catch(ArgumentException){gpuThrew=true;}
        if(!gpuThrew)throw new Exception("GPU patch must refuse out-of-range writes");
    }
    var gpuFlareOut=GpuVertexPatch.Flare(gpuPoints,[true,true,true],.05f);
    if(Vector3.Distance(gpuFlareOut[0],gpuPoints[0])>1e-5f)throw new Exception("flare must keep the top fixed");
    var gpuHem=new Vector2(0,1f/30);
    float gpuBefore=Vector2.Distance(new(gpuPoints[1].X,gpuPoints[1].Z),gpuHem),gpuAfter=Vector2.Distance(new(gpuFlareOut[1].X,gpuFlareOut[1].Z),gpuHem);
    if(!(MathF.Abs(gpuAfter-gpuBefore-.05f)<1e-4f&&gpuFlareOut[1].Y==gpuPoints[1].Y))throw new Exception($"flare at the hem: {gpuBefore} -> {gpuAfter}");
    Console.WriteLine("PASS GPU vertex patch: Float3/Half4 round trip, untouched bytes, bounds, flare");
}
{
    // 0.5.47: followers take the inverse-distance blend of nearby solver vertices.
    var folSources=new[]{new Vector3(0,0,0),new Vector3(.1f,0,0),new Vector3(5,0,0)};
    var folTargets=new[]{new Vector3(.01f,0,0),new Vector3(3,0,0),new Vector3(.05f,0,0)};
    var folMap=GpuVertexPatch.BuildFollowers(folSources,folTargets,[true,true,false],.08f,4);
    if(folMap[0] is not {} folNear||folMap[1]!=null||folMap[2]!=null||folNear.Sources.Length!=1||folNear.Sources[0]!=0)throw new Exception("follower search");
    var folDelta=new[]{new Vector3(0,.02f,0),new Vector3(0,.04f,0),Vector3.Zero};
    var folWide=GpuVertexPatch.BuildFollowers(folSources,[new Vector3(.05f,0,0)],[true],.2f,4)[0]!.Value;
    var folMid=GpuVertexPatch.Blend(folWide,folDelta);
    if(MathF.Abs(folMid.Y-.03f)>1e-4f)throw new Exception($"follower blend midway: {folMid}");
    var folMasked=GpuVertexPatch.BuildFollowers(folSources,[new Vector3(.01f,0,0)],[true],.2f,4,[false,true,true])[0]!.Value;
    if(folMasked.Sources.Contains(0))throw new Exception("follower source mask");
    // A wide triangle straddling a "thigh" (sphere r=.07 at the origin): vertices outside, centre inside.
    var pushPoints=new[]{new Vector3(-.1f,0,.03f),new Vector3(.1f,0,.03f),new Vector3(0,.1f,.03f)};
    var pushRest=new[]{new Vector3(-.1f,0,.2f),new Vector3(.1f,0,.2f),new Vector3(0,.1f,.2f)};
    GpuVertexPatch.SkinProbe sphereProbe=(Vector3 p,out float signed,out Vector3 normal)=>{
        float l=p.Length();normal=l>1e-6f?p/l:Vector3.UnitZ;signed=l-.07f;return l<.15f;};
    int pushCount=GpuVertexPatch.PushFacesOut(pushPoints,pushRest,[0,1,2],[true,true,true],sphereProbe,.003f,out float pushMax,4);
    var pushCentre=(pushPoints[0]+pushPoints[1]+pushPoints[2])/3;
    if(pushCount!=3||!(pushCentre.Length()>=.07f))throw new Exception($"face push: {pushCount} pushed, centre depth {pushCentre.Length()-.07f}");
    // Modelled clipping (rest already as deep) is tolerated.
    var keepPoints=new[]{new Vector3(-.1f,0,.03f),new Vector3(.1f,0,.03f),new Vector3(0,.1f,.03f)};
    int keepCount=GpuVertexPatch.PushFacesOut(keepPoints,(Vector3[])keepPoints.Clone(),[0,1,2],[true,true,true],sphereProbe,.003f,out _);
    if(keepCount!=0)throw new Exception("face push must tolerate authored clipping");
    Console.WriteLine($"PASS GPU followers and face push: straddling face lifted {pushMax*1000:F0} mm");
}
{
    // 0.5.48: human.pbd parsing, race path, parent fallback, skinning with the deformation.
    var pbdBytes=new byte[256];
    void PbdI32(int at,int v)=>System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(pbdBytes.AsSpan(at),v);
    void PbdU16(int at,int v)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pbdBytes.AsSpan(at),(ushort)v);
    void PbdI16(int at,int v)=>System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pbdBytes.AsSpan(at),(short)v);
    void PbdF(int at,float v)=>System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(pbdBytes.AsSpan(at),v);
    void PbdMatrix(int at,float[] m){for(int k=0;k<12;k++)PbdF(at+4*k,m[k]);}
    void PbdName(int at,string n){System.Text.Encoding.ASCII.GetBytes(n).CopyTo(pbdBytes.AsSpan(at));}
    PbdI32(0,3);
    int[] pbdRace={101,201,1401},pbdOffset={0,64,128};
    for(int k=0;k<3;k++){PbdU16(4+12*k,pbdRace[k]);PbdU16(6+12*k,k);PbdI32(8+12*k,pbdOffset[k]);PbdF(12+12*k,1);}
    int[] pbdParent={-1,0,1};
    for(int k=0;k<3;k++){PbdI16(40+8*k,pbdParent[k]);PbdI16(42+8*k,k<2?k+1:-1);PbdI16(44+8*k,-1);PbdU16(46+8*k,k);}
    // c0201: j_kosi +0.1 Y (odd bone count -> 2 bytes padding)
    PbdI32(64,1);PbdU16(68,56);PbdMatrix(72,[1,0,0,0, 0,1,0,.1f, 0,0,1,0]);PbdName(120,"j_kosi");
    // c1401: j_kosi scale X 2, j_sk_b_a_l +0.05 Z
    PbdI32(128,2);PbdU16(132,104);PbdU16(134,111);PbdMatrix(136,[2,0,0,0, 0,1,0,0, 0,0,1,0]);PbdMatrix(184,[1,0,0,0, 0,1,0,0, 0,0,1,.05f]);
    PbdName(232,"j_kosi");PbdName(239,"j_sk_b_a_l");
    var pbd=RacialDeformer.Parse(pbdBytes);
    if(pbd.Path(201,1401) is not [2]||pbd.Path(101,1401) is not [1,2]||pbd.Path(1401,201)!=null||pbd.Path(201,201) is not [])throw new Exception("pbd race path");
    string? PbdParentOf(string n)=>n switch{"j_sk_b_b_l"=>"j_sk_b_a_l","j_sk_b_a_l"=>"j_kosi",_=>null};
    var pbdAll=pbd.Compose(101,1401,["j_kosi","j_sk_b_a_l","j_sk_b_b_l"],PbdParentOf,out var pbdStatus)!;
    var pbdKosi=Vector3.Transform(Vector3.UnitX,pbdAll["j_kosi"]);var pbdSkirt=Vector3.Transform(Vector3.UnitX,pbdAll["j_sk_b_b_l"]);
    if(Vector3.Distance(pbdKosi,new(2,.1f,0))>1e-5f||Vector3.Distance(pbdSkirt,new(1,.1f,.05f))>1e-5f)throw new Exception($"pbd compose: {pbdKosi} {pbdSkirt} ({pbdStatus})");
    var pbdOne=pbd.Compose(201,1401,["j_kosi"],PbdParentOf,out _)!;
    var pbdRig=new[]{new GarmentSkinning.BonePose("j_kosi",-1,Vector3.Zero,Quaternion.Identity,Vector3.One)};
    var pbdSkinned=GarmentSkinning.Skin([Vector3.UnitX],[[new(0,1f)]],["j_kosi"],pbdRig,pbdRig,pbdOne);
    var pbdOffsets=GarmentSkinning.BindOffsets([new Vector3(.1f,0,0)],[[new(0,1f)]],["j_kosi"],pbdRig,pbdRig,pbdOne);
    if(Vector3.Distance(pbdSkinned[0],new(2,0,0))>1e-5f||Vector3.Distance(pbdOffsets[0],new(.05f,0,0))>1e-5f)throw new Exception("skin with racial deformation");
    Console.WriteLine("PASS racial deformer: pbd parse, race path, parent fallback, skin and bind offsets ("+pbdStatus+")");
}
{
    // 0.5.49: held push rises at once and fades instead of flickering off.
    var holdMemory=new Vector3[1];
    var holdPush=new[]{new Vector3(0,.01f,0)};GpuVertexPatch.HoldPush(holdPush,holdMemory);
    if(holdPush[0].Y!=.01f)throw new Exception("held push must rise at once");
    holdPush=[Vector3.Zero];GpuVertexPatch.HoldPush(holdPush,holdMemory,.5f);
    if(MathF.Abs(holdPush[0].Y-.005f)>1e-6f)throw new Exception("held push must fade");
    for(int holdStep=0;holdStep<40;holdStep++){holdPush=[Vector3.Zero];GpuVertexPatch.HoldPush(holdPush,holdMemory,.5f);}
    if(holdPush[0]!=Vector3.Zero)throw new Exception("held push must reach zero");
    Console.WriteLine("PASS held face push: rises at once, fades out");
}
{
    // 0.5.51: pelvis capsule capped to the garment's own waist ring.
    var capRing=Enumerable.Range(0,32).Select(k=>new Vector3(.12f*MathF.Cos(k*MathF.Tau/32),0,.12f*MathF.Sin(k*MathF.Tau/32))).ToArray();
    float capR=CapsuleFit.OutsideRadius(new BodyCapsule(new(0,-.1f,0),new(0,.1f,0),.16f),capRing,.005f);
    if(MathF.Abs(capR-.115f)>1e-4f)throw new Exception($"pelvis cap radius {capR}");
    if(!float.IsNaN(CapsuleFit.OutsideRadius(new BodyCapsule(Vector3.Zero,Vector3.UnitY,.1f),capRing.Take(3),.005f)))throw new Exception("cap needs enough points");
    Console.WriteLine("PASS pelvis capsule cap: 160 mm -> 115 mm inside a 120 mm waist");
}
{
    // 0.5.53: a push is shared with nearby layers (pleats) and fades with distance.
    var spreadRest=new[]{Vector3.Zero,new Vector3(0,0,.005f),new Vector3(.02f,0,0),new Vector3(.1f,0,0),new Vector3(0,.01f,0)};
    var spreadPush=new[]{new Vector3(0,0,.01f),Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.Zero};
    var spreadNb=GpuVertexPatch.Neighbours(spreadRest,.03f);
    GpuVertexPatch.SpreadPush(spreadPush,spreadRest,spreadNb,[true,true,true,true,false],.03f);
    if(!(spreadPush[1].Z>.008f&&spreadPush[2].Z>0&&spreadPush[2].Z<spreadPush[1].Z&&spreadPush[3]==Vector3.Zero&&spreadPush[4]==Vector3.Zero&&spreadPush[0].Z==.01f))
        throw new Exception($"spread push: {string.Join(",",spreadPush)}");
    Console.WriteLine("PASS spread face push: nearby layers follow, far and pinned do not");
}
{
    // 0.5.54: auxiliary (garment-internal) faces survive merge and lower-body filtering.
    GarmentSkinning.Influence[][] auxW=[[new(0,1f)],[new(0,1f)],[new(0,1f)]];
    var auxSkin=(new[]{Vector3.Zero,Vector3.UnitX,Vector3.UnitY},new[]{0,1,2},auxW,new[]{"j_kosi"},false);
    var auxShorts=(new[]{Vector3.Zero,Vector3.UnitZ,Vector3.UnitY},new[]{0,1,2},auxW,new[]{"j_asi_a_l"},true);
    var auxMerged=BodySurfaceSource.MergeTagged([auxSkin,auxShorts],"t").LowerBody();
    if(auxMerged.AuxiliaryFaces is not [false,true])throw new Exception("auxiliary face tags: "+string.Join(",",auxMerged.AuxiliaryFaces));
    if(BodySurfaceSource.Merge([(auxSkin.Item1,auxSkin.Item2,auxSkin.Item3,auxSkin.Item4)],"u").AuxiliaryFaces.Length!=0)throw new Exception("untagged merge");
    Console.WriteLine("PASS auxiliary body faces tagged through merge and lower-body filter");
}
{
    // 0.5.55: seam duplicates stay welded after a per-bone deformation.
    var seamOriginal=new[]{new Vector3(1,0,0),new Vector3(1,0,0),new Vector3(0,1,0)};
    var seamDeformed=new[]{new Vector3(1.10f,0,0),new Vector3(1.12f,0,0),new Vector3(0,1.2f,0)};
    var seamKept=RacialDeformer.KeepCoincident(seamOriginal,seamDeformed);
    if(seamKept[0]!=seamKept[1]||MathF.Abs(seamKept[0].X-1.11f)>1e-5f||seamKept[2]!=seamDeformed[2])throw new Exception("seam weld after deformation");
    // Two triangles sharing an edge through seam duplicates (1/3 and 2/4).
    var quadOriginal=new[]{Vector3.Zero,Vector3.UnitX,Vector3.UnitY,Vector3.UnitX,Vector3.UnitY,new Vector3(1,1,0)};
    var quadDeformed=new[]{Vector3.Zero,new Vector3(1.01f,0,0),new Vector3(0,1.01f,0),new Vector3(.99f,0,0),new Vector3(0,.99f,0),new Vector3(1,1,0)};
    var seamSolver=new GarmentXpbd(RacialDeformer.KeepCoincident(quadOriginal,quadDeformed),[0,1,2,3,5,4],[true,true,true,true,true,true],0,true);
    if(seamSolver.VertexToNode[1]!=seamSolver.VertexToNode[3]||seamSolver.VertexToNode[2]!=seamSolver.VertexToNode[4])throw new Exception("solver must still weld the seam");
    Console.WriteLine("PASS seam duplicates stay welded after racial deformation");
}
{
    // 0.5.56: the deformed rest equals skinning in the bind pose (model-space
    // bind as "current"), for a two-bone chain with a parent-local reference.
    var drRig=new[]{new GarmentSkinning.BonePose("j_kosi",-1,new(0,1,0),Quaternion.Identity,Vector3.One),
        new GarmentSkinning.BonePose("j_sk_f_a_l",0,new(0,-.2f,.1f),Quaternion.CreateFromAxisAngle(Vector3.UnitX,.3f),Vector3.One)};
    var drBind=GarmentSkinning.BindModel(drRig);
    var drModel=drRig.Select((b,i)=>{Matrix4x4.Decompose(drBind[i],out var sc,out var r,out var t);return b with{Position=t,Rotation=r,Scale=sc};}).ToArray();
    var drDeform=new Dictionary<string,Matrix4x4>{["j_kosi"]=Matrix4x4.CreateScale(1.1f,1,1.05f),["j_sk_f_a_l"]=Matrix4x4.CreateScale(1.1f,1,1.05f)*Matrix4x4.CreateTranslation(0,.01f,0)};
    Vector3[] drPoints=[new(.1f,.8f,.12f),new(-.05f,.7f,.15f)];
    GarmentSkinning.Influence[][] drW=[[new(0,.6f),new(1,.4f)],[new(1,1f)]];
    var drRest=GarmentSkinning.DeformBind(drPoints,drW,["j_kosi","j_sk_f_a_l"],drDeform);
    var drSkin=GarmentSkinning.Skin(drPoints,drW,["j_kosi","j_sk_f_a_l"],drRig,drModel,drDeform);
    for(int i=0;i<2;i++)if(Vector3.Distance(drRest[i],drSkin[i])>1e-4f)throw new Exception($"deformed rest {drRest[i]} vs bind-pose skin {drSkin[i]}");
    Console.WriteLine("PASS deformed rest matches bind-pose skinning");
}
{
    // 0.5.57: bind-pose tolerance pushes posed clipping out but keeps authored overlap.
    GpuVertexPatch.SkinProbe tolProbe=(Vector3 p,out float signed,out Vector3 normal)=>{
        float l=p.Length();normal=l>1e-6f?p/l:Vector3.UnitZ;signed=l-.07f;return l<.15f;};
    var tolPoints=new[]{new Vector3(-.1f,0,.03f),new Vector3(.1f,0,.03f),new Vector3(0,.1f,.03f)};
    int tolPushed=GpuVertexPatch.PushFacesOut(tolPoints,null,[0,1,2],[true,true,true],tolProbe,.003f,out _,4,tolerance:[float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity]);
    var tolKeep=new[]{new Vector3(-.1f,0,.03f),new Vector3(.1f,0,.03f),new Vector3(0,.1f,.03f)};
    int tolKept=GpuVertexPatch.PushFacesOut(tolKeep,null,[0,1,2],[true,true,true],tolProbe,.003f,out _,4,tolerance:[-.05f,-.05f,-.05f]);
    if(tolPushed!=3||tolKept!=0)throw new Exception($"bind tolerance: pushed {tolPushed}, kept {tolKept}");
    Console.WriteLine("PASS face push with bind-pose tolerance");
}
{
    // 0.5.58: a particle that crosses a leg's centre comes back out on its own side;
    // one that slides around the skin keeps its new side.
    var sideLeg=new[]{new BodyCapsule(new(0,0,0),new(0,-.4f,0),.07f)};
    var sideSolver=new GarmentLegSides();
    Vector3[] sideP=[new(.08f,-.2f,0),new(.08f,-.2f,0)],sidePrev=(Vector3[])sideP.Clone(),sideV=new Vector3[2];float[] sideW=[1,1];
    sideSolver.Apply(sideP,sidePrev,sideV,sideW,sideLeg,Vector3.UnitZ,.003f);
    sideP[0]=new(-.02f,-.2f,0);        // pushed through the middle to the other side
    sideP[1]=new(0,-.2f,.068f);        // slid around the front, still near the skin
    sideSolver.Apply(sideP,sidePrev,sideV,sideW,sideLeg,Vector3.UnitZ,.003f);
    sideP[1]=new(-.068f,-.2f,0);       // continues around to the inner side
    int sideFix=sideSolver.Apply(sideP,sidePrev,sideV,sideW,sideLeg,Vector3.UnitZ,.003f);
    if(!(sideP[0].X>.07f&&MathF.Abs(sideP[0].Y+.2f)<1e-5f&&sideP[1].X<-.06f&&sideFix==0))throw new Exception($"leg sides: {sideP[0]} {sideP[1]} fix {sideFix}");
    Console.WriteLine("PASS leg side memory: crossing corrected, sliding around kept");
}
{
    // 0.5.59: segment-to-axis distance and thigh-root side memory.
    var tlLeg=new BodyCapsule(new(0,0,0),new(0,-.4f,0),.07f);
    if(MathF.Abs(GarmentLegSides.SegmentDistance(new(-.2f,-.2f,0),new(.2f,-.2f,0),tlLeg))>1e-5f||
       MathF.Abs(GarmentLegSides.SegmentDistance(new(.1f,-.2f,0),new(.2f,-.2f,0),tlLeg)-.1f)>1e-5f||
       MathF.Abs(GarmentLegSides.SegmentDistance(new(.1f,.1f,0),new(.1f,.2f,0),tlLeg)-MathF.Sqrt(.02f))>1e-5f)throw new Exception("segment distance");
    var tlSides=new GarmentLegSides();
    Vector3[] tlP=[new(0,.03f,.08f)],tlPrev=(Vector3[])tlP.Clone(),tlV=new Vector3[1];
    tlSides.Apply(tlP,tlPrev,tlV,[1f],[tlLeg],Vector3.UnitZ,.003f);
    tlP[0]=new(0,.03f,-.02f);   // crossed front-to-back at the thigh root, above the joint
    if(tlSides.Apply(tlP,tlPrev,tlV,[1f],[tlLeg],Vector3.UnitZ,.003f)!=1||!(tlP[0].Z>.07f))throw new Exception("thigh root side: "+tlP[0]);
    Console.WriteLine("PASS through-leg targets and thigh-root side memory");
}
{
    // 0.5.62: solid skin (signed distance per bone segment).
    // Open tube (a "thigh" cut at both ends), radius 7 cm, 40 cm long, outward winding.
    var sdfPts=new List<Vector3>();var sdfIdx=new List<int>();int sdfRing=24,sdfRows=17;
    for(int r=0;r<sdfRows;r++)for(int k=0;k<sdfRing;k++){float a=k*MathF.Tau/sdfRing;sdfPts.Add(new(.07f*MathF.Cos(a),-.4f*r/(sdfRows-1),.07f*MathF.Sin(a)));}
    for(int r=0;r+1<sdfRows;r++)for(int k=0;k<sdfRing;k++){
        int a0=r*sdfRing+k,a1=r*sdfRing+(k+1)%sdfRing,b0=a0+sdfRing,b1=a1+sdfRing;
        sdfIdx.AddRange([a0,b0,a1,a1,b0,b1]);
    }
    var sdfRest=sdfPts.ToArray();
    var sdf=BodySdf.Build(sdfRest,sdfIdx.ToArray(),new int[sdfRest.Length]);
    sdf.Update(sdfRest,null);
    bool okMid=sdf.Query(new(0,-.2f,0),out float dMid,out var nMid);
    bool okDeep=sdf.Query(new(.05f,-.2f,0),out float dDeep,out var nDeep);
    bool okOut=sdf.Query(new(.1f,-.2f,0),out float dOut,out _);
    bool okEnd=sdf.Query(new(0,-.44f,0),out float dEnd,out _);
    if(!(okMid&&MathF.Abs(dMid+.07f)<.006f&&okDeep&&MathF.Abs(dDeep+.02f)<.006f&&nDeep.X>.9f&&okOut&&MathF.Abs(dOut-.03f)<.006f&&(!okEnd||dEnd>0)))
        throw new Exception($"sdf tube: mid {dMid} deep {dDeep} n {nDeep} out {dOut} end {okEnd}:{dEnd}");
    // The segment follows its skin: rotate the leg 60 degrees and move it.
    var sdfRot=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,1.05f);var sdfMove=new Vector3(.3f,.1f,-.2f);
    var sdfNow=sdfRest.Select(v=>Vector3.Transform(v,sdfRot)+sdfMove).ToArray();
    sdf.Update(sdfNow,null);
    var sdfProbe=Vector3.Transform(new Vector3(.05f,-.2f,0),sdfRot)+sdfMove;
    if(!sdf.Query(sdfProbe,out float dMoved,out var nMoved)||MathF.Abs(dMoved+.02f)>.006f||Vector3.Dot(nMoved,Vector3.Transform(Vector3.UnitX,sdfRot))<.9f)
        throw new Exception($"sdf moved: {dMoved} {nMoved}");
    // A particle buried 5 cm deep is pushed all the way out on its own side.
    Vector3[] sdfP=[sdfProbe];
    for(int it=0;it<10;it++)sdf.Project(sdfP,[1f],null,.003f,.02f,null);
    var sdfAxis=Vector3.Transform(new Vector3(0,-.2f,0),sdfRot)+sdfMove;
    float sdfR=Vector3.Distance(sdfP[0],sdfAxis);
    if(!(sdfR>.07f&&Vector3.Dot(sdfP[0]-sdfAxis,Vector3.Transform(Vector3.UnitX,sdfRot))>0))throw new Exception($"sdf push out: radius {sdfR}");
    Console.WriteLine($"PASS solid skin: tube depth {dMid*1000:F0} mm, follows a moved leg, buried particle pushed out to {sdfR*1000:F0} mm ({sdf.Cells} cells)");
}
{
    // 0.5.63: skin friction carries resting cloth with a moving leg segment.
    var frPts=new List<Vector3>();var frIdx=new List<int>();
    for(int r=0;r<17;r++)for(int k=0;k<24;k++){float a=k*MathF.Tau/24;frPts.Add(new(.07f*MathF.Cos(a),-.4f*r/16,.07f*MathF.Sin(a)));}
    for(int r=0;r<16;r++)for(int k=0;k<24;k++){int a0=r*24+k,a1=r*24+(k+1)%24,b0=a0+24,b1=a1+24;frIdx.AddRange([a0,b0,a1,a1,b0,b1]);}
    var frRest=frPts.ToArray();var fr=BodySdf.Build(frRest,frIdx.ToArray(),new int[frRest.Length]);
    fr.Update(frRest,null);
    // The leg slides 2 cm along +Z (sideways under the cloth resting on its top side at +X).
    var frMoved=frRest.Select(v=>v+new Vector3(0,0,.02f)).ToArray();fr.Update(frMoved,null);
    Vector3[] frP=[new(.072f,-.2f,0)],frPrev=[new(.072f,-.2f,0)];
    fr.BeginStep(1);fr.Project(frP,[1f],null,.003f,.02f,null);
    fr.Friction(frP,frPrev,[1f],1f);
    if(!(MathF.Abs(frP[0].Z-.02f)<.002f))throw new Exception("skin friction must carry the cloth: "+frP[0]);
    Console.WriteLine("PASS skin friction carries cloth with the leg");
}
{
    // 0.5.64: solid skin side memory - a particle swept past the middle exits on its own side.
    var ksPts=new List<Vector3>();var ksIdx=new List<int>();
    for(int r=0;r<17;r++)for(int k=0;k<24;k++){float a=k*MathF.Tau/24;ksPts.Add(new(.07f*MathF.Cos(a),-.4f*r/16,.07f*MathF.Sin(a)));}
    for(int r=0;r<16;r++)for(int k=0;k<24;k++){int a0=r*24+k,a1=r*24+(k+1)%24,b0=a0+24,b1=a1+24;ksIdx.AddRange([a0,b0,a1,a1,b0,b1]);}
    var ksRest=ksPts.ToArray();var ks=BodySdf.Build(ksRest,ksIdx.ToArray(),new int[ksRest.Length]);ks.Update(ksRest,null);
    Vector3[] ksPrev=[new(.075f,-.2f,0)];ks.BeginStep(ksPrev,[1f]);
    Vector3[] ksP=[new(-.02f,-.2f,0)];
    for(int it=0;it<12;it++)ks.Project(ksP,[1f],null,.003f,.02f,null);
    if(!(ksP[0].X>.03f&&new Vector2(ksP[0].X,ksP[0].Z).Length()>.07f))throw new Exception("solid skin side memory: "+ksP[0]);
    ks.KeepSides=false;ks.BeginStep(ksPrev,[1f]);Vector3[] ksQ=[new(-.02f,-.2f,0)];
    for(int it=0;it<12;it++)ks.Project(ksQ,[1f],null,.003f,.02f,null);
    if(!(ksQ[0].X<-.03f))throw new Exception("without side memory the nearest side wins: "+ksQ[0]);
    Console.WriteLine("PASS solid skin side memory: swept particle exits on its own side");
}
{
    // 0.5.65: a sheet resting across a thigh with all vertices outside but its
    // middle sunk 1 cm into the leg is lifted by face/edge samples.
    var fcPts=new List<Vector3>();var fcIdx=new List<int>();
    for(int r=0;r<17;r++)for(int k=0;k<24;k++){float a=k*MathF.Tau/24;fcPts.Add(new(.07f*MathF.Cos(a),-.4f*r/16,.07f*MathF.Sin(a)));}
    for(int r=0;r<16;r++)for(int k=0;k<24;k++){int a0=r*24+k,a1=r*24+(k+1)%24,b0=a0+24,b1=a1+24;fcIdx.AddRange([a0,b0,a1,a1,b0,b1]);}
    var fcRest=fcPts.ToArray();var fc=BodySdf.Build(fcRest,fcIdx.ToArray(),new int[fcRest.Length]);fc.Update(fcRest,null);
    Vector3[] fcP=[new(.06f,-.1f,-.15f),new(.06f,-.1f,.15f),new(.06f,-.3f,.15f),new(.06f,-.3f,-.15f)];
    (int,int,int)[] fcFaces=[(0,1,2),(0,2,3)];float[] fcW=[1,1,1,1];
    fc.BeginStep(fcP,fcW);fc.BeginFaces(fcP,fcW,fcFaces);
    for(int it=0;it<12;it++){fc.ProjectFaces(fcP,fcW,fcFaces,null,.003f,.02f,null);fc.Project(fcP,fcW,null,.003f,.02f,null);}
    var fcMid=(fcP[0]+fcP[1])*.5f;
    if(!(new Vector2(fcMid.X,fcMid.Z).Length()>=.069f&&fc.FaceContacts>0))throw new Exception($"face contact: mid {fcMid}, contacts {fc.FaceContacts}");
    Console.WriteLine("PASS solid skin face contact lifts a sheet off the thigh");
}
{
    // 0.5.66: a face hugging a thigh (vertices on the skin, chord dips in) is left alone.
    var sgPts=new List<Vector3>();var sgIdx=new List<int>();
    for(int r=0;r<17;r++)for(int k=0;k<24;k++){float a=k*MathF.Tau/24;sgPts.Add(new(.07f*MathF.Cos(a),-.4f*r/16,.07f*MathF.Sin(a)));}
    for(int r=0;r<16;r++)for(int k=0;k<24;k++){int a0=r*24+k,a1=r*24+(k+1)%24,b0=a0+24,b1=a1+24;sgIdx.AddRange([a0,b0,a1,a1,b0,b1]);}
    var sgRest=sgPts.ToArray();var sg=BodySdf.Build(sgRest,sgIdx.ToArray(),new int[sgRest.Length]);sg.Update(sgRest,null);
    float sgA=.6f;   // vertices 0.6 rad apart on the skin (+3 mm)
    Vector3[] sgP=[new(.073f*MathF.Cos(-sgA),-.15f,.073f*MathF.Sin(-sgA)),new(.073f*MathF.Cos(sgA),-.15f,.073f*MathF.Sin(sgA)),new(.073f,-.25f,0)];
    var sgBefore=(Vector3[])sgP.Clone();(int,int,int)[] sgFaces=[(0,1,2)];float[] sgW=[1,1,1];
    sg.BeginStep(sgP,sgW);sg.BeginFaces(sgP,sgW,sgFaces);
    for(int it=0;it<12;it++)sg.ProjectFaces(sgP,sgW,sgFaces,null,.003f,.02f,null);
    float sgMoved=sgP.Zip(sgBefore,(x,y)=>Vector3.Distance(x,y)).Max();
    if(sgMoved>.002f)throw new Exception($"hugging face pushed {sgMoved*1000:F1} mm");
    Console.WriteLine("PASS hugging face left alone (chord sag tolerated)");
}
{
    // 0.5.67: a twin keeps its own pose while sharing the grids.
    var twPts=new List<Vector3>();var twIdx=new List<int>();
    for(int r=0;r<17;r++)for(int k=0;k<24;k++){float a=k*MathF.Tau/24;twPts.Add(new(.07f*MathF.Cos(a),-.4f*r/16,.07f*MathF.Sin(a)));}
    for(int r=0;r<16;r++)for(int k=0;k<24;k++){int a0=r*24+k,a1=r*24+(k+1)%24,b0=a0+24,b1=a1+24;twIdx.AddRange([a0,b0,a1,a1,b0,b1]);}
    var twRest=twPts.ToArray();var tw=BodySdf.Build(twRest,twIdx.ToArray(),new int[twRest.Length]);tw.Update(twRest,null);
    var twin=tw.Twin();twin.Update(twRest.Select(v=>v+new Vector3(.2f,0,0)).ToArray(),null);
    tw.Query(new(.05f,-.2f,0),out float twA,out _);twin.Query(new(.25f,-.2f,0),out float twB,out _);
    if(MathF.Abs(twA+.02f)>.006f||MathF.Abs(twB+.02f)>.006f)throw new Exception($"sdf twin: {twA} {twB}");
    Console.WriteLine("PASS solid skin twin follows its own pose");
}
{
    // 0.5.69: ground plane; segment box test does not change answers.
    var gdPts=new List<Vector3>();var gdIdx=new List<int>();
    for(int r=0;r<17;r++)for(int k=0;k<24;k++){float a=k*MathF.Tau/24;gdPts.Add(new(.07f*MathF.Cos(a),-.4f*r/16,.07f*MathF.Sin(a)));}
    for(int r=0;r<16;r++)for(int k=0;k<24;k++){int a0=r*24+k,a1=r*24+(k+1)%24,b0=a0+24,b1=a1+24;gdIdx.AddRange([a0,b0,a1,a1,b0,b1]);}
    var gdRest=gdPts.ToArray();var gd=BodySdf.Build(gdRest,gdIdx.ToArray(),new int[gdRest.Length]);
    var gdRot=Quaternion.CreateFromAxisAngle(Vector3.UnitX,1.2f);gd.Update(gdRest.Select(v=>Vector3.Transform(v,gdRot)+new Vector3(1,2,3)).ToArray(),null);
    var gdProbe=Vector3.Transform(new Vector3(.05f,-.2f,0),gdRot)+new Vector3(1,2,3);
    if(!gd.Query(gdProbe,out float gdD,out _)||MathF.Abs(gdD+.02f)>.006f||gd.Query(new Vector3(5,5,5),out _,out _))throw new Exception("sdf box test");
    var gdCloth=new GarmentXpbd([new(0,.6f,0),new(.1f,.6f,0),new(0,.5f,.1f),new(.1f,.5f,.1f)],[0,1,2,1,3,2],[true,true,true,true],.2f,false){GroundY=.45f};
    for(int k=0;k<120;k++)gdCloth.Step(1f/120,new ClothSettings{Gravity=9.8f,Stretch=1,Bend=0,Damping=0,Inertia=0,Iterations=4,Gap=.003f,Body=true,Self=false},Vector3.Zero,Quaternion.Identity,[]);
    float gdLow=gdCloth.P.Min(p=>p.Y);
    if(gdLow<.45f||gdCloth.PinnedCount<4&&gdLow>.47f)throw new Exception($"ground: lowest {gdLow}, pinned {gdCloth.PinnedCount}");
    Console.WriteLine("PASS ground plane and segment box test");
}
{
    // 0.5.70: a pose applied at once is blended in over the transition time.
    var tlA=new GarmentPoseTimeline.Pose(0,Vector3.Zero,Quaternion.Identity,Quaternion.Identity,[],[Vector3.Zero],[Vector3.Zero]);
    var tlB=tlA with{Time=.016,Nodes=[new Vector3(0,0,.4f)],Render=[new Vector3(0,0,.4f)]};
    var tl=new GarmentPoseTimeline();tl.Add(tlA);
    float tlJump=tl.JumpTo(tlB.Render,null);
    if(MathF.Abs(tlJump-.4f)>1e-5f)throw new Exception("jump size");
    tl.BeginTransition(.6);for(double tlT=.016;tlT<.75;tlT+=.05)tl.Add(tlB with{Time=tlT});
    float tlEarly=tl.EvaluateSmooth(.1).Render[0].Z,tlMid=tl.EvaluateSmooth(.3).Render[0].Z,tlEnd=tl.EvaluateSmooth(.65).Render[0].Z;
    if(!(tlEarly<.05f&&MathF.Abs(tlMid-.2f)<.02f&&MathF.Abs(tlEnd-.4f)<1e-5f&&!tl.InTransition))throw new Exception($"transition {tlEarly} {tlMid} {tlEnd}");
    Console.WriteLine("PASS pose jump blended over the transition");
}
{
    // 0.5.71: combining a top's own skin with the worn legs' skin.
    var cbA=new BodySurfaceSource([Vector3.Zero,Vector3.UnitX,Vector3.UnitY],[0,1,2],[[new(0,1f)],[new(0,1f)],[new(0,1f)]],["j_kosi"],"top");
    var cbB=new BodySurfaceSource([Vector3.Zero,Vector3.UnitZ,Vector3.UnitY],[0,1,2],[[new(0,1f)],[new(1,1f)],[new(1,.5f),new(0,.5f)]],["j_asi_a_l","j_kosi"],"legs"){AuxiliaryFaces=[true]};
    var cb=BodySurfaceSource.Combine(cbA,cbB);
    if(cb.Points.Length!=6||cb.Indices[3]!=3||cb.Palette.Length!=2||cb.Weights[4][0].Bone!=0||cb.Weights[3][0].Bone!=1||cb.AuxiliaryFaces is not [false,true])
        throw new Exception("combine body sources");
    Console.WriteLine("PASS body sources combined (palette remapped, faces offset)");
}
{
    // 0.5.72: a top (neck to below the hips) calibrates against its box, not its top centre.
    var topAlign=new GarmentPoseAlignment();
    var topLo=new Vector3(-.3f,.35f,-.15f);var topHi=new Vector3(.3f,1.25f,.15f);
    topAlign.MeasureRigid(new Vector3(0,.65f,0),Quaternion.Identity,topLo,topHi);
    if(topAlign.RawDistance<.5f)throw new Exception("top test setup");
    var topCaps=GarmentLegProxy.FromBones(new(-.08f,.65f,0),new(.08f,.65f,0),new(-.08f,.35f,0),new(.08f,.35f,0),new(-.08f,0,0),new(.08f,0,0),topLo,topHi,.07f,.05f,.08f,0);
    if(topCaps.Length!=5)throw new Exception("top capsules");
    topAlign.Clear();Reject(()=>topAlign.MeasureRigid(new Vector3(0,2.5f,0),Quaternion.Identity,topLo,topHi));
    Console.WriteLine("PASS top garments calibrate against the garment box");
}
{
    // 0.5.73: a top with coat tails bound only to the pelvis (no skirt bones).
    var hp=new[]{"j_sebo_c","j_kosi","j_asi_a_l"};
    var pts=new List<Vector3>();var ws=new List<GarmentSkinning.Influence[]>();var idx=new List<int>();
    const int cols=8;float[] ys=[1.40f,1.30f,1.20f,1.10f,1.02f,.95f,.85f,.75f,.65f,.55f];
    for(int j=0;j<ys.Length;j++)for(int i=0;i<cols;i++){
        pts.Add(new(i*.03f,ys[j],0));
        ws.Add(ys[j]>=1.2f?[new(0,1f)]:ys[j]>=1.1f?[new(0,.5f),new(1,.5f)]:[new(1,1f)]);
    }
    for(int j=0;j+1<ys.Length;j++)for(int i=0;i+1<cols;i++){int a=j*cols+i;idx.AddRange([a,a+1,a+cols,a+1,a+cols+1,a+cols]);}
    var r=GarmentSegmentation.Classify(pts.ToArray(),idx.ToArray(),ws.ToArray(),hp);
    if(r.Hanging==null||r.HangingFaces==0||r.ClothFaces==0)throw new Exception("hanging tails not found: "+r.Summary);
    bool chestFree=Enumerable.Range(0,idx.Count/3).Any(f=>r.Cloth[f]&&idx.Skip(3*f).Take(3).Any(v=>pts[v].Y>1.15f));
    bool tailCloth=Enumerable.Range(0,idx.Count/3).Where(f=>idx.Skip(3*f).Take(3).All(v=>pts[v].Y<.7f)).All(f=>r.Cloth[f]);
    if(chestFree||!tailCloth)throw new Exception($"hanging selection chest {chestFree} tail {tailCloth}: {r.Summary}");
    var pins=SkirtFit.WeightPins(hp,ws.ToArray(),free:r.Hanging);
    int lowest=(ys.Length-1)*cols;
    if(pins==null||pins[lowest]||!pins[0])throw new Exception("hanging tail must be free, torso pinned");
    var off=GarmentSegmentation.Classify(pts.ToArray(),idx.ToArray(),ws.ToArray(),hp,hangingParts:false);
    if(off.ClothFaces!=0)throw new Exception("hanging parts toggle off");
    Console.WriteLine($"PASS hanging coat tails without skirt bones: {r.Summary}");
}
{
    // 0.5.74: stockings / boots (leg-bone weighted) count as leg collider; skirt panels do not.
    var lp=new[]{"j_asi_b_l","j_asi_c_l","j_sk_f_a_l","j_kosi"};
    GarmentSkinning.Influence[][] lw=[[new(0,1f)],[new(0,.5f),new(1,.5f)],[new(1,1f)],[new(2,1f)],[new(2,.5f),new(3,.5f)],[new(3,1f)]];
    var lf=GarmentSegmentation.LegFaces([0,1,2,3,4,5,0,1,3],lw,lp);
    if(!lf[0]||lf[1]||lf[2])throw new Exception("leg wear faces");
    Console.WriteLine("PASS leg wear (stockings/boots) faces");
}
{
    // 0.5.75: a tilted gravity direction (model laid down by a Brio rotation) and its tilted floor.
    var tc=new GarmentXpbd([new(0,.6f,0),new(.1f,.6f,0),new(0,.5f,.1f),new(.1f,.5f,.1f),new(0,.4f,0),new(.1f,.4f,0)],[0,1,2,1,3,2,2,3,4,3,5,4],[true,true,true,true,true,true],.2f,false){Down=new Vector3(1,0,0),GroundY=-.3f};
    var tc0=tc.P.ToArray();
    for(int k=0;k<120;k++)tc.Step(1f/120,new ClothSettings{Gravity=9.8f,Stretch=1,Bend=0,Damping=0,Inertia=0,Iterations=4,Gap=.003f,Body=true,Self=false},Vector3.Zero,Quaternion.Identity,[]);
    int tcMoved=Enumerable.Range(0,tc.P.Length).Count(i=>tc.P[i].X>tc0[i].X+.02f);
    float tcFloor=tc.P.Max(p=>p.X);
    if(tcMoved==0||tcFloor>.3f-.002f)throw new Exception($"tilted gravity: moved {tcMoved}, max x {tcFloor}");
    if(GarmentFeel.Inversion(Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-MathF.PI/2),Vector3.UnitX)>1e-4f||GarmentFeel.Inversion(Quaternion.Identity,-Vector3.UnitY)<.99f)throw new Exception("inversion up axis");
    Console.WriteLine($"PASS tilted gravity and floor (moved {tcMoved}, max x {tcFloor:F3})");
}
{
    // 0.5.76: a coat ring bound to both thighs is a leg-driven drape; a legging tube is not.
    var dp=new[]{"j_sebo_c","j_kosi","j_asi_a_l","j_asi_a_r"};
    var pts=new List<Vector3>();var ws=new List<GarmentSkinning.Influence[]>();var idx=new List<int>();
    void DrapeTube(Vector3 c,float radius,float[] ys,Func<float,float,GarmentSkinning.Influence[]> w){
        int start=pts.Count;const int around=12;
        foreach(var y in ys)for(int i=0;i<around;i++){float a=2*MathF.PI*i/around;var p=c+new Vector3(radius*MathF.Cos(a),y,radius*MathF.Sin(a));pts.Add(p);ws.Add(w(p.X,y));}
        for(int j=0;j+1<ys.Length;j++)for(int i=0;i<around;i++){int a=start+j*around+i,b=start+j*around+(i+1)%around;idx.AddRange([a,b,a+around,b,b+around,a+around]);}
    }
    // Torso and coat: chest above, waist, then a ring below bound to the thighs by side.
    DrapeTube(Vector3.Zero,.18f,[1.40f,1.30f,1.20f,1.10f,1.02f,.95f,.85f,.75f,.65f,.55f],(x,y)=>
        y>=1.2f?[new(0,1f)]:y>=1.1f?[new(0,.5f),new(1,.5f)]:y>=.95f?[new(1,1f)]:x<0?[new(1,.3f),new(2,.7f)]:[new(1,.3f),new(3,.7f)]);
    int coatVerts=pts.Count;
    // A legging around the left leg only.
    DrapeTube(new Vector3(-.09f,0,0),.06f,[.85f,.70f,.55f,.40f],(x,y)=>[new(2,1f)]);
    var r=GarmentSegmentation.Classify(pts.ToArray(),idx.ToArray(),ws.ToArray(),dp);
    if(r.LegDriven==null)throw new Exception("leg-driven drape not found: "+r.Summary);
    bool ringOk=Enumerable.Range(0,coatVerts).Where(i=>pts[i].Y<.9f).All(i=>r.LegDriven[i]);
    bool leggingOk=Enumerable.Range(coatVerts,pts.Count-coatVerts).All(i=>!r.LegDriven[i]&&!r.Hanging![i]);
    if(!ringOk||!leggingOk)throw new Exception($"drape ring {ringOk} legging {leggingOk}: {r.Summary}");
    var rw=GarmentSegmentation.RebindToPelvis(ws.ToArray(),dp,r.LegDriven,out var rp);
    int low=Enumerable.Range(0,coatVerts).First(i=>pts[i].Y<.6f);
    if(rp.Length!=dp.Length||rw[low].Length!=1||rw[low][0].Bone!=1||MathF.Abs(rw[low][0].Weight-1)>1e-5f||rw[coatVerts]!=ws[coatVerts])throw new Exception("rebind to pelvis");
    Console.WriteLine($"PASS leg-driven coat drape: {r.Summary}");
}
{
    // 0.6.0: character export pieces.
    var exRnd=new Random(7);
    for(int exK=0;exK<50;exK++){
        var exQ=Quaternion.Normalize(new Quaternion((float)exRnd.NextDouble()-.5f,(float)exRnd.NextDouble()-.5f,(float)exRnd.NextDouble()-.5f,(float)exRnd.NextDouble()-.5f));
        var exBack=CharacterFbx.FromEulerXyzDegrees(CharacterFbx.EulerXyzDegrees(exQ));
        var exV=new Vector3(.3f,-.7f,.5f);
        if(Vector3.Distance(Vector3.Transform(exV,exQ),Vector3.Transform(exV,exBack))>1e-3f)throw new Exception("euler round trip");
    }
    var exRef=new GarmentSkinning.BonePose[]{new("n_root",-1,Vector3.Zero,Quaternion.Identity,Vector3.One),new("j_kosi",0,new(0,1,0),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.3f),Vector3.One)};
    var exBind=GarmentSkinning.BindModel(exRef);
    var exLocal=CharacterFbx.Local(exBind[1],exBind[0]);
    if(Vector3.Distance(exLocal.T,new Vector3(0,1,0))>1e-5f)throw new Exception("bone local");
    var exBones=exRef.Select((eb,ei)=>new FbxBone(eb.Name,eb.Parent,exBind[ei],eb.Position,eb.Rotation,eb.Scale)).ToList();
    var exMesh=new FbxMesh("tri",[new(0,1,0),new(.1f,1,0),new(0,1.1f,0)],[Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],[new(0,0),new(1,0),new(0,1)],[0,1,2],
        [[new(0,1f)],[new(0,.5f),new(1,.5f)],[new(1,1f)]],["j_kosi","n_root"],0);
    var exFbx=CharacterFbx.Build([exMesh],exBones,[new FbxMaterial("mat","tex_base.png","tex_norm.png",Vector3.One)]);
    if(exFbx.MissingWeights!=0||exFbx.Bytes.Length<1000||System.Text.Encoding.ASCII.GetString(exFbx.Bytes,0,18)!="Kaydara FBX Binary")throw new Exception("fbx build");
    Console.WriteLine("FBXB64 "+Convert.ToBase64String(exFbx.Bytes));
    var exPng=ImageExport.Png(2,1,[255,0,0,255,0,255,0,128]);
    Console.WriteLine("PNGB64 "+Convert.ToBase64String(exPng));
    var exDds=ImageExport.Dds(8,8,1,ImageExport.Block.Bc1,new byte[32]);
    if(exDds.Length!=4+124+20+32)throw new Exception("exDds size "+exDds.Length);
    // Hidden submesh (attribute 0b10 off) and a shape key replacing one index.
    var exIdx=new[]{0,1,2,2,1,3};
    ExportGeometry.ApplyShape(exIdx,[(1,4)],5);
    var exVis=ExportGeometry.VisibleTriangles(exIdx,[new(0,3,0),new(3,3,2)],1,out int exHid);
    if(exHid!=1||exVis.Length!=3||exVis[1]!=4)throw new Exception("visible/shape");
    var exKeep=ExportGeometry.Compact(exVis,5,out var exCi);
    if(exKeep.Length!=3||exCi.Max()!=2)throw new Exception("compact");
    // Material texture list.
    var exStrings=System.Text.Encoding.ASCII.GetBytes("chara/a_base.tex\0chara/a_norm.tex\0character.shpk\0");
    var exMtrl=new byte[16+8+exStrings.Length];
    BitConverter.GetBytes((ushort)exStrings.Length).CopyTo(exMtrl,8);BitConverter.GetBytes((ushort)34).CopyTo(exMtrl,10);exMtrl[12]=2;
    BitConverter.GetBytes((ushort)0).CopyTo(exMtrl,16);BitConverter.GetBytes((ushort)17).CopyTo(exMtrl,20);exStrings.CopyTo(exMtrl,24);
    var (exShpk,exTexs)=ExportFiles.ReadMaterial(exMtrl);
    if(exShpk!="character.shpk"||exTexs.Length!=2||ExportFiles.Role(exTexs[0])!=ExportFiles.TextureRole.Diffuse||ExportFiles.Role(exTexs[1])!=ExportFiles.TextureRole.Normal)throw new Exception("exMtrl");
    Console.WriteLine("PASS character export pieces (euler, fbx, exPng, exDds, shapes, submeshes, exMtrl)");
}
{
    // 0.6.1: colour table bake and normal conversion.
    var ctStrings=System.Text.Encoding.ASCII.GetBytes("a_base.tex\0character.shpk\0");
    int ctAdd=4,ctSet=2048;
    var ctMtrl=new byte[16+ctStrings.Length+ctAdd+ctSet];
    BitConverter.GetBytes((ushort)ctSet).CopyTo(ctMtrl,6);BitConverter.GetBytes((ushort)ctStrings.Length).CopyTo(ctMtrl,8);BitConverter.GetBytes((ushort)11).CopyTo(ctMtrl,10);ctMtrl[15]=(byte)ctAdd;
    ctStrings.CopyTo(ctMtrl,16);int ctExtra=16+ctStrings.Length;ctMtrl[ctExtra]=0x4;ctMtrl[ctExtra+2]=0x53;
    int ctOff=ctExtra+ctAdd;
    void Row(int r,float red,float green,float blue){int o=ctOff+r*64;BitConverter.GetBytes(BitConverter.HalfToUInt16Bits((Half)red)).CopyTo(ctMtrl,o);BitConverter.GetBytes(BitConverter.HalfToUInt16Bits((Half)green)).CopyTo(ctMtrl,o+2);BitConverter.GetBytes(BitConverter.HalfToUInt16Bits((Half)blue)).CopyTo(ctMtrl,o+4);}
    Row(2,1,0,0);Row(3,0,0,1);
    var ct=ExportMaterialBake.ReadColorTable(ctMtrl);
    if(ct==null||!ct.Dawntrail||ct.Diffuse.Length!=32||ct.Diffuse[2]!=new Vector3(1,0,0))throw new Exception("color table");
    // id: pair 1 (R=17), G=0 -> row 2 (red); G=255 -> row 3 (blue).
    var ctId=new ExportMaterialBake.Image(2,1,[17,0,0,255,17,255,0,255]);
    var ctOut=ExportMaterialBake.BakeTable(ct,null,ctId,null);
    if(ctOut.Rgba[0]!=255||ctOut.Rgba[2]!=0||ctOut.Rgba[4]!=0||ctOut.Rgba[6]!=255)throw new Exception("bake "+string.Join(",",ctOut.Rgba));
    var ctN=ExportMaterialBake.NormalForUnity(new(1,1,[128,128,10,77]));
    if(ctN.Rgba[2]<250||ctN.Rgba[3]!=255)throw new Exception("normal");
    if(!ExportMaterialBake.UnityNormalMeta("x.png").Contains("textureType: 1"))throw new Exception("meta");
    Console.WriteLine("PASS colour table bake, normal conversion");
}
