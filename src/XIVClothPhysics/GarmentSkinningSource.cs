using Lumina.Data.Files;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    static void ReadLiftSkin(MdlFile file,LiftMesh mesh){
        try{
            if(mesh.Role is not (MeshRole.EquipmentCandidate or MeshRole.Body)||mesh.Points.Length>(mesh.Role==MeshRole.Body?BodySurface.MaxVertices:GarmentXpbd.MaxNodes))return;
            var m=file.Meshes[mesh.MeshId];var h=file.FileHeader;
            var d=file.VertexDeclarations[mesh.MeshId].VertexElements;
            var w=d.Where(e=>e.Usage==1&&e.UsageIndex==0).ToArray();var i=d.Where(e=>e.Usage==2&&e.UsageIndex==0).ToArray();
            if(w.Length!=1||i.Length!=1||w[0].Type!=8||i[0].Type!=5||m.BoneTableIndex>=file.BoneTables.Length)
                throw new ArgumentException("Unsupported skin declaration/palette");
            var a=w[0];var b=i[0];
            if(a.Stream>=m.VertexStreamCount||b.Stream>=m.VertexStreamCount||a.Stream>=m.VertexBufferStride.Length||b.Stream>=m.VertexBufferStride.Length||
               a.Stream>=m.VertexBufferOffset.Length||b.Stream>=m.VertexBufferOffset.Length||
               a.Offset+4>m.VertexBufferStride[a.Stream]||b.Offset+4>m.VertexBufferStride[b.Stream])throw new ArgumentException("Invalid skin streams");
            var palette=file.BoneTables[m.BoneTableIndex];int n=Math.Min((int)palette.BoneCount,palette.BoneIndex.Length);
            var vb=file.Data.AsSpan(checked((int)h.VertexOffset[mesh.Lod]),checked((int)h.VertexBufferSize[mesh.Lod]));
            var names=palette.BoneIndex.Take(n).Select(index=>index<file.BoneNameOffsets.Length?MeshClassification.ReadString(file.Strings,file.BoneNameOffsets[index]):throw new ArgumentException("Invalid skin bone name index")).ToArray();
            var weights=GarmentSkinning.Decode(vb,mesh.Points.Length,(long)m.VertexBufferOffset[a.Stream]+a.Offset,m.VertexBufferStride[a.Stream],
                (long)m.VertexBufferOffset[b.Stream]+b.Offset,m.VertexBufferStride[b.Stream],n);
            mesh.SkinPalette=names;mesh.SkinWeights=weights;mesh.SkinStatus=$"{weights.Length} weighted vertices | {weights.SelectMany(x=>x).Select(x=>x.Bone).Distinct().Count()} used bones";
        }catch(Exception ex){mesh.SkinStatus=ex.Message;}
    }
}
