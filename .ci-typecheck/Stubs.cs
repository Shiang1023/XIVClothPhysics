// Temporary: type-check plugin glue without the Dalamud SDK. Not shipped.
using System.Diagnostics;
using System.Numerics;
namespace Dalamud.Bindings.ImGui {
    public sealed class DrawList { public void AddLine(Vector2 a,Vector2 b,uint c,float t){} public void AddTriangle(Vector2 a,Vector2 b,Vector2 c,uint col,float t){} }
    public static class ImGui {
        public static bool CollapsingHeader(string s)=>true; public static void TextWrapped(string s){} public static bool Button(string s)=>false;
        public static void SameLine(){} public static bool Checkbox(string s,ref bool v)=>false; public static bool SliderFloat(string s,ref float v,float a,float b,string f="%.3f")=>false;
        public static void Separator(){} public static void TextUnformatted(string s){}
        public static DrawList GetWindowDrawList()=>new(); public static object GetMainViewport()=>new(); public static DrawList GetBackgroundDrawList(object v)=>new();
    }
}
namespace XIVClothPhysics {
    internal sealed class BrioSkirtLayer { public bool FadeOnInvalid{get;set;} public Dictionary<string,Vector3> AppliedSnapshot()=>new(); }
    internal static class SkeletonProbe { internal static string? VanillaEquipmentPath(nint a,int slot,out string s){s="";return null;} }
    public sealed class Configuration { public Dictionary<string,GarmentProfile> Profiles {get;set;}=new(); }
    public sealed class Pi { public void SavePluginConfig(Configuration c){} }
    public sealed class LocalPlayerStub { public nint Address; }
    public sealed class Objects { public LocalPlayerStub? LocalPlayer; }
    public readonly record struct GarmentActorSampleStub(GarmentActorKey Key);
    public sealed partial class Plugin {
        sealed class LiftMesh { public int Lod,MeshId; public Vector3[] Points=[]; public int[] Indices=[]; public MeshRole Role; public string[] SkinPalette=[]; public GarmentSkinning.Influence[][] SkinWeights=[]; public string SkinStatus=""; public bool[] SelectedFaces=[]; public bool[] AutoBody=[]; public string AutoStatus=""; public int SelectedFaceCount=>SelectedFaces.Count(x=>x); }
        sealed class LiftLod { public int Index; public LiftMesh[] Meshes=[]; }
        sealed class Probe { public GarmentSkinning.BonePose[] SkinReference=[],SkinCurrent=[]; public string SkinStatus=""; }
        sealed class Gui { public bool WorldToScreen(Vector3 w,out Vector2 s){s=default;return false;} }
        LiftLod[] liftLods=[]; int liftLod,liftMesh,meshSlot; string liftFileHash="",garmentStatus=""; LiftMesh? garmentSource; GarmentPoseTimeline.Pose? garmentAppliedPose;
        readonly Probe garmentBoneProbe=new(); readonly Gui gameGui=new(); readonly Configuration config=new(); readonly Pi pi=new(); readonly Stopwatch clock=new(); readonly Objects objects=new();
        Vector3 garmentOrigin; Quaternion garmentRotation=Quaternion.Identity; BodyCapsule[] garmentLocalCapsules=[];
        float garmentThigh,garmentCalf,garmentPelvis,garmentColliderOffset; bool garmentRun,garmentPoseInterrupted;
        static string T(string a,string b)=>a; void ResetPoseSync(){} void RebaseGarmentExperiment(){} void InitGarment(LiftMesh m){} void StepGarment(){} void StopSkirtWrite(){}
        void PublishSkirtWrite(LiftMesh m,GarmentXpbd g,bool f){} bool WritebackReady(LiftMesh m,GarmentXpbd g)=>false;
        BrioSkirtLayer? skirtLayer; GarmentXpbd? garment; bool garmentSyncPose; double garmentLastValidPose; readonly GarmentPoseTimeline garmentTimeline=new();
        ClothSettings garmentSettings=new(); readonly GarmentAnimationGuide garmentGuide=new();
        GarmentActorSampleStub? ResolveGarmentActor()=>null;
        void Use(GarmentXpbd g,Matrix4x4 m,GarmentPoseTimeline.Pose p,LiftMesh lm){PrepareBodySurface(lm);SampleBodySkin(true,v=>v);StepBodySurface();FitCapsulesToBody();DrawBodySourceCapture();DrawBodySurfaceControls(g);DrawBodySurfacePreview(v=>default);DrawBodySurfaceWorld(m,p);
            DrawStabilityControls(g);CaptureAppliedWriteback();_=SkinCurrentForTargets();_=CanHoldPose(0);DrawSimpleFeel(g);DrawFeelControls(g);
            AutoSegmentLoaded();AutoSegment(lm,true);ApplySavedProfile();SaveProfile(lm);MarkProfileDirty();FlushProfile();DrawProfileControls();
            HeadlessGarmentTick();_=GarmentSourceAddress();RememberEquipment();CheckEquipmentChange(0);DrawFrameTickControls(g);}
    }
}
