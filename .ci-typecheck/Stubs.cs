// Temporary: type-check plugin glue without the Dalamud SDK. Not shipped.
using System.Numerics;
namespace Dalamud.Bindings.ImGui {
    public sealed class DrawList { public void AddLine(Vector2 a,Vector2 b,uint c,float t){} public void AddTriangle(Vector2 a,Vector2 b,Vector2 c,uint col,float t){} }
    public static class ImGui {
        public static bool CollapsingHeader(string s)=>true; public static void TextWrapped(string s){} public static bool Button(string s)=>false;
        public static void SameLine(){} public static bool Checkbox(string s,ref bool v)=>false; public static void Separator(){} public static void TextUnformatted(string s){} public static bool SliderFloat(string s,ref float v,float a,float b,string f="%.3f")=>false;
        public static DrawList GetWindowDrawList()=>new(); public static object GetMainViewport()=>new(); public static DrawList GetBackgroundDrawList(object v)=>new();
    }
}
namespace XIVClothPhysics {
    internal sealed class BrioSkirtLayer { public bool FadeOnInvalid{get;set;} public Dictionary<string,Vector3> AppliedSnapshot()=>new(); }
    public sealed partial class Plugin {
        sealed class LiftMesh { public int Lod,MeshId; public Vector3[] Points=[]; public int[] Indices=[]; public MeshRole Role; public string[] SkinPalette=[]; public GarmentSkinning.Influence[][] SkinWeights=[]; public string SkinStatus=""; }
        sealed class LiftLod { public LiftMesh[] Meshes=[]; }
        sealed class Probe { public GarmentSkinning.BonePose[] SkinReference=[],SkinCurrent=[]; public string SkinStatus=""; }
        sealed class Gui { public bool WorldToScreen(Vector3 w,out Vector2 s){s=default;return false;} }
        LiftLod[] liftLods=[]; int liftLod; LiftMesh? garmentSource; GarmentPoseTimeline.Pose? garmentAppliedPose;
        readonly Probe garmentBoneProbe=new(); readonly Gui gameGui=new();
        Vector3 garmentOrigin; Quaternion garmentRotation=Quaternion.Identity; BodyCapsule[] garmentLocalCapsules=[];
        float garmentThigh,garmentCalf,garmentPelvis,garmentColliderOffset; bool garmentRun,garmentPoseInterrupted;
        static string T(string a,string b)=>a; void ResetPoseSync(){}
        BrioSkirtLayer? skirtLayer; GarmentXpbd? garment; void InitGarment(LiftMesh m){} bool garmentSyncPose; double garmentLastValidPose; readonly GarmentPoseTimeline garmentTimeline=new();
        ClothSettings garmentSettings=new(); readonly GarmentAnimationGuide garmentGuide=new(); void RebaseGarmentExperiment(){}
        void Use3(GarmentXpbd g){DrawSimpleFeel(g);DrawFeelControls(g);}
        void Use2(GarmentXpbd g){DrawStabilityControls(g);CaptureAppliedWriteback();_=SkinCurrentForTargets();_=CanHoldPose(0);}
        void Use(GarmentXpbd g,Matrix4x4 m,GarmentPoseTimeline.Pose p){PrepareBodySurface(new());SampleBodySkin(true,v=>v);StepBodySurface();FitCapsulesToBody();DrawBodySourceCapture();DrawBodySurfaceControls(g);DrawBodySurfacePreview(v=>default);DrawBodySurfaceWorld(m,p);_=BodyCoreScale;_=bodyCaptured;}
    }
}
