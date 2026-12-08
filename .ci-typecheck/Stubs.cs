// Temporary: type-check plugin glue without the Dalamud SDK. Not shipped.
using System.Numerics;
namespace Dalamud.Bindings.ImGui {
    public static class ImGui { public static bool Button(string s)=>false; public static void TextWrapped(string s){} public static void PushID(string s){} public static void PopID(){} }
}
namespace XIVClothPhysics {
    internal static class SkeletonProbe { internal static string? VanillaEquipmentPath(nint a,int slot,out string s){s="";return null;} }
    public sealed class Ipc<T1,T2>{ public T2 InvokeFunc(T1 a)=>default!; }
    public sealed class Ipc0<T>{ public T InvokeFunc()=>default!; }
    public sealed class Pi { public Ipc0<T> GetIpcSubscriber<T>(string n)=>new(); public Ipc<T1,T2> GetIpcSubscriber<T1,T2>(string n)=>new(); }
    public sealed class Client { public bool IsGPosing; }
    public readonly record struct GarmentActorSampleStub(GarmentActorKey Key);
    public sealed partial class Plugin {
        sealed class LiftMesh { public int SelectedFaceCount; }
        sealed class LiftLod { public LiftMesh[] Meshes=[]; }
        LiftLod[] liftLods=[]; int meshSlot; string mdlPath=""; readonly Pi pi=new(); readonly Client client=new();
        static string T(string a,string b)=>a;
        GarmentActorSampleStub? ResolveGarmentActor()=>null; void DrawGarmentActorSelection(){}
        void LoadLocalModel(byte[] b,string t,string l){} void LoadMesh(string? s=null){}
        void Use(){DrawWornDetect();DetectWornGarment();}
    }
}
