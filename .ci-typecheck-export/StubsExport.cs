// Temporary: type-check the export glue against the real Lumina package. Not shipped.
using System.Numerics;
using Lumina.Data;
using Lumina.Data.Files;
namespace Dalamud.Bindings.ImGui {
    public static class ImGui {
        public static bool CollapsingHeader(string s)=>false; public static void TextWrapped(string s){} public static bool Button(string s)=>false;
        public static bool Checkbox(string s,ref bool v)=>false; public static void TextUnformatted(string s){} public static void SetClipboardText(string s){}
    }
}
namespace Dalamud.IoC { public sealed class PluginServiceAttribute:System.Attribute{} }
namespace Dalamud.Interface.Textures {
    public record struct TextureModificationArgs(){ public int DxgiFormat{get;set;} }
    public record struct RawImageSpecification(int Width,int Height,int Pitch,int DxgiFormat);
    public interface IDalamudTextureWrap:IDisposable{}
    public interface ISharedImmediateTexture{ Task<IDalamudTextureWrap> RentAsync(CancellationToken t=default); }
}
namespace Dalamud.Plugin.Services {
    using Dalamud.Interface.Textures;
    public interface ITextureProvider{ ISharedImmediateTexture GetFromGame(string p); ISharedImmediateTexture GetFromFile(string p); }
    public interface ITextureReadbackProvider{ Task<(RawImageSpecification Specification,byte[] RawData)> GetRawImageAsync(IDalamudTextureWrap w,TextureModificationArgs a=default,bool leaveWrapOpen=false,CancellationToken t=default); }
}
namespace XIVClothPhysics {
    public sealed partial class Plugin {
        string T(string a,string b)=>a;
        readonly record struct GarmentActorSample(GarmentActorKey Key,string Name,Vector3 Position,float Rotation);
        GarmentActorSample? ResolveGarmentActor()=>null;
        sealed class Sub<A,R>{public R InvokeFunc(A a)=>default!;}
        sealed class PI{public Sub<A,R> GetIpcSubscriber<A,R>(string n)=>new(); public bool Inject(object o,params object[] s)=>true;}
        readonly PI pi=new();
        sealed class Data{public FileResource? GetFile(string p)=>null; public T? GetFile<T>(string p) where T:FileResource=>null;}
        readonly Data data=new();
        MdlFile ReadModel(string actual)=>throw new NotImplementedException();
        static int MdlRace(string path)=>0;
        RacialDeformer? racialPbd;
    }
    internal sealed class SkeletonProbe {
        internal sealed record ExportModelSample(int Slot,string Name,uint AttributeMask,uint ShapeMask,string[] Materials);
        internal static ExportModelSample[]? SampleExportModels(nint player,out string status){status="";return null;}
        internal static System.Numerics.Vector4[]? SampleCustomizeColors(nint p)=>null;
        public void Sample(nint player,nint expectedPose=0,bool allowLocal=false,bool includeSkin=false){}
        public GarmentSkinning.BonePose[] SkinReference=[],SkinCurrent=[];
        public string Status="",SkinStatus="";
        internal static int ActorRace(nint actor)=>0;
    }
}
