// Temporary: type-check plugin glue without the Dalamud SDK. Not shipped.
using System.Diagnostics;
using System.Numerics;
namespace Dalamud.Game.ClientState.Objects.Types { public interface IGameObject { nint Address{get;} ushort ObjectIndex{get;} ulong GameObjectId{get;} } }
namespace Dalamud.Bindings.ImGui {
    public static class ImGui { public static bool Checkbox(string s,ref bool v)=>false; public static void TextWrapped(string s){} }
}
namespace XIVClothPhysics {
    public sealed class Client { public bool IsGPosing; }
    public sealed class Objects { public Dalamud.Game.ClientState.Objects.Types.IGameObject? this[int i]=>null; }
    public readonly record struct GarmentActorSampleStub(GarmentActorKey Key);
    public sealed partial class Plugin {
        sealed class LiftMesh { public int Lod,MeshId; public Vector3[] Points=[]; public int[] Indices=[]; public string[] SkinPalette=[]; public GarmentSkinning.Influence[][] SkinWeights=[]; public bool[] SelectedFaces=[]; public int SelectedFaceCount=>0; }
        readonly Client client=new(); readonly Objects objects=new(); readonly Stopwatch clock=new();
        LiftMesh? garmentSource; GarmentPoseTimeline.Pose? garmentAppliedPose; int meshSlot; string loadedPath=""; bool open,garmentRun,garmentPoseInterrupted,garmentSkinPins,garmentSyncPose,garmentPureSkin;
        int garmentMotion; GarmentActorKey? garmentGposeSelected,garmentRootActor;
        static string T(string a,string b)=>a; GarmentActorSampleStub? ResolveGarmentActor()=>null; GarmentSkinning.BonePose[] SkinCurrentForTargets()=>[];
        bool BodyMeshWanted; BodySurface? bodySurface; Vector3 garmentOrigin; Quaternion garmentRotation; ClothSettings garmentSettings=new();
        void Use(LiftMesh m,GarmentXpbd g){DrawSkirtWrite(m,g,true);}
    }
}
