// Temporary: type-check plugin glue without the Dalamud SDK. Not shipped.
using System.Diagnostics;
using System.Numerics;
namespace Dalamud.Bindings.ImGui {
    public static class ImGui {
        public static bool CollapsingHeader(string s)=>false; public static void TextWrapped(string s){} public static bool Button(string s)=>false;
        public static bool SliderFloat(string s,ref float v,float a,float b,string f)=>false; public static bool Checkbox(string s,ref bool v)=>false;
        public static void SameLine(){} public static void SetClipboardText(string s){} public static bool InputInt(string s,ref int v)=>false; public static bool IsItemHovered()=>false; public static void Separator(){} public static void TextUnformatted(string s){} public static void SetTooltip(string s){}
        public static ImDrawListPtr GetBackgroundDrawList(ImGuiViewportPtr v)=>default; public static ImGuiViewportPtr GetMainViewport()=>default;
    }
    public struct ImGuiViewportPtr{}
    public struct ImDrawListPtr{ public void AddTriangle(System.Numerics.Vector2 a,System.Numerics.Vector2 b,System.Numerics.Vector2 c,uint col,float t){} public void AddCircleFilled(System.Numerics.Vector2 c,float r,uint col){} 
    }
}
namespace Lumina.Data.Files { public class MdlFile { public Header FileHeader; public byte[] Data=[]; public struct Header{ public byte LodCount; public uint[] VertexOffset,VertexBufferSize;} } }
namespace FFXIVClientStructs.FFXIV.Client.Graphics.Scene { public unsafe struct DrawObject{} public struct Human{ public ushort RaceSexId; } public unsafe struct CharacterBase{ public int SlotCount; public FFXIVClientStructs.FFXIV.Client.Graphics.Render.Model** Models; } }
namespace FFXIVClientStructs.FFXIV.Client.Game.Object { public unsafe struct GameObject{ public FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject* DrawObject; } }
namespace FFXIVClientStructs.FFXIV.Client.System.Resource.Handle { public struct ResourceHandle{ public uint RefCount; } public struct ModelResourceHandle{} }
namespace FFXIVClientStructs.FFXIV.Client.Graphics.Render { public unsafe struct Model{ public FFXIVClientStructs.FFXIV.Client.System.Resource.Handle.ModelResourceHandle* ModelResourceHandle; } }
namespace XIVClothPhysics {
    internal sealed unsafe partial class SkeletonProbe {
        static bool Read<T>(nint a,out T v) where T:unmanaged{v=default;return false;}
        static bool ArrayRead<T>(nint a,int c,out T[] v) where T:unmanaged{v=[];return false;}
        public GarmentSkinning.BonePose[] SkinReference=[],SkinCurrent=[]; public string Status="";
    }
    public sealed class UiB { public bool DisableGposeUiHide,DisableUserUiHide,DisableCutsceneUiHide; public event Action? Draw; public void Fire()=>Draw?.Invoke(); }
    public sealed class Pi { public UiB UiBuilder=new(); }
    public sealed class Cfg { public bool ShowDuringGpose; }
    public sealed class Client { public bool IsGPosing; public uint TerritoryType; }
    public sealed class Gui { public bool GameUiHidden; public bool WorldToScreen(Vector3 w,out Vector2 s){s=default;return false;} }
    public sealed partial class Plugin {
        sealed class LiftLod { public int Index; public LiftMesh[] Meshes=[]; }
        LiftLod[] liftLods=[];
        bool BodyMeshWanted=>false; BodySurface? bodySurface; Vector3 garmentOrigin; Quaternion garmentRotation; ClothSettings garmentSettings=new();
        sealed class LiftMesh { public MeshRole Role; public int Lod,MeshId,VertexOffset,Stride,PositionOffset,Type; public Vector3[] Points=[]; public int[] Indices=[]; public string[] SkinPalette=[]; public GarmentSkinning.Influence[][] SkinWeights=[]; public int SelectedFaceCount=>0; public bool[] VertexMask()=>[]; public bool[] AutoHanging=[]; public string AutoStatus=""; }
        void UseRest(LiftMesh m){_=GarmentRestPoints(m);RebuildGarmentRest(m);}
        readonly Pi pi=new(); readonly Cfg config=new(); readonly Client client=new(); readonly Gui gameGui=new(); readonly Stopwatch clock=new();
        LiftMesh? garmentSource; GarmentPoseTimeline.Pose? garmentAppliedPose; int meshSlot; bool open,garmentRun; string skirtWriteStatus="";
        SkeletonProbe garmentBoneProbe=new();
        string bodySourceStatus="",bodySkinStatus="",garmentPelvisFitStatus="",bodyFitStatus=""; bool garmentDeepTargets,bodyAutoFit,garmentKeepSides,garmentThroughLeg; int garmentSideFlips; float garmentThroughLegCount; GarmentAnimationGuide garmentGuide=new(); bool bodyUntrap; float bodyBand,bodyCoreScale; bool garmentPelvisFit; float garmentPelvisCap; object? bodyAutoFitFor; bool garmentGround,garmentSmoothJumps; double garmentMs; float garmentJumpSeconds,garmentLastJump; int garmentJumpCount; string autoLegsStatus=""; bool bodyAutoLegsEnabled; void RequestAutoLegs(){} BodySurfaceSource? bodyAutoLegs; int bodyAutoLegsRace; string garmentCollisionStatus=""; bool autoHangingParts,bodyLegGarments,garmentSceneGravity,garmentLegDrapeTargets; void ResetPoseSync(){} string garmentGravityStatus=""; void AutoSegmentLoaded(){} GarmentPoseTimeline garmentTimeline=new(); string T(string a,string b)=>a; string loadedPath="",mdlPath="",garmentStatus=""; GarmentXpbd? garment; bool garmentWeightPins,garmentWeld; float garmentAnchor; void PrepareBodySurface(LiftMesh m){} object? bodyCaptured; BodySurfaceSource? bodyActiveSource; bool bodyInvertNormals; bool garmentPoseInterrupted; void RestartGarment(bool p=false,bool k=false){}
        sealed class Dm{ public Fl? GetFile(string p)=>null; } sealed class Fl{ public byte[] Data=[]; } readonly Dm data=new(); void StopSkirtWrite(){} nint? GarmentSourceAddress()=>null;
        void Use(LiftMesh m,GarmentXpbd g,Lumina.Data.Files.MdlFile f){DrawGpuVertexControls(m);PublishGpuVertices(m,g,true);GpuWatch();GpuFollowOff();RememberLodVertexData(f);bool h=HiddenByGame;GpuRestore("x");DrawGpuFollowerOverlay(default);DrawGpuPushOverlay(default,default);DrawSimpleRealSkirt(m);DrawCollisionFixes();ApplyCollisionFixDefaults();EnsureBodySdf();DrawRacialDeformControls();_=GpuDiagnostics();garmentModelRace=MdlRace("a/c0201e0001_dwn.mdl");}
    }
}
