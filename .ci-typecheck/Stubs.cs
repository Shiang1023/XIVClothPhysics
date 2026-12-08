using System.Numerics;
namespace XIVClothPhysics {
    public sealed partial class Plugin {
        sealed class LiftMesh { public int Lod,MeshId; public Vector3[] Points=[]; public string[] SkinPalette=[]; public GarmentSkinning.Influence[][] SkinWeights=[]; public string SkinStatus=""; }
        static void Use(Lumina.Data.Files.MdlFile f,LiftMesh m)=>ReadLiftSkin(f,m);
    }
}
