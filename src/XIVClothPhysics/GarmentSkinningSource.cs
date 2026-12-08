using Lumina.Data.Files;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    // V5: Lumina's bone tables. V6 (Dawntrail vanilla): re-read from raw bytes,
    // after checking that the computed position really holds the bone-name offsets.
    static int[] BonePalette(MdlFile file,int table,string layout){
        if(!MdlBoneTables.IsV6(file.FileHeader.Version)){
            var p=file.BoneTables[table];return p.BoneIndex.Take(Math.Min((int)p.BoneCount,p.BoneIndex.Length)).Select(x=>(int)x).ToArray();
        }
        var mh=file.ModelHeader;
        long names=MdlBoneTables.BoneNameOffsetPosition(file.FileHeader.VertexDeclarationCount,file.Strings.Length,mh.ElementIdCount,mh.ExtraLodEnabled,
            mh.MeshCount,mh.AttributeCount,mh.TerrainShadowMeshCount,mh.SubmeshCount,mh.TerrainShadowSubmeshCount,mh.MaterialCount);
        var data=file.Data.AsSpan();
        if(names+4L*mh.BoneCount>data.Length)throw new ArgumentException("V6 bone table position out of range | "+layout);
        for(int b=0;b<mh.BoneCount;b++)
            if(BitConverter.ToUInt32(data.Slice(checked((int)(names+4L*b)),4))!=file.BoneNameOffsets[b])throw new ArgumentException("V6 bone table position mismatch | "+layout);
        var tables=MdlBoneTables.ReadV6(data,names+4L*mh.BoneCount,mh.BoneTableCount,mh.BoneCount,out var how)??throw new ArgumentException("V6 bone tables unreadable | "+layout);
        return tables[table];
    }
    static void ReadLiftSkin(MdlFile file,LiftMesh mesh){
        try{
            // 0.5.34: every role (custom mod material names included), capped by size.
            if(mesh.Points.Length>BodySurface.MaxVertices)return;
            var m=file.Meshes[mesh.MeshId];var h=file.FileHeader;
            var d=file.VertexDeclarations[mesh.MeshId].VertexElements;
            var w=d.Where(e=>e.Usage==1).OrderBy(e=>e.UsageIndex).ToArray();var i=d.Where(e=>e.Usage==2).OrderBy(e=>e.UsageIndex).ToArray();
            string layout=$"weights [{string.Join(",",w.Select(e=>$"s{e.Stream}/t{e.Type}/u{e.UsageIndex}"))}] indices [{string.Join(",",i.Select(e=>$"s{e.Stream}/t{e.Type}/u{e.UsageIndex}"))}]";
            if(w.Length==0||i.Length==0||m.BoneTableIndex>=file.ModelHeader.BoneTableCount)throw new ArgumentException("Unsupported skin declaration/palette: "+layout);
            int[] boneIndices=BonePalette(file,m.BoneTableIndex,layout);int n=boneIndices.Length;
            var vb=file.Data.AsSpan(checked((int)h.VertexOffset[mesh.Lod]),checked((int)h.VertexBufferSize[mesh.Lod]));
            var names=boneIndices.Select(index=>index<file.BoneNameOffsets.Length?MeshClassification.ReadString(file.Strings,file.BoneNameOffsets[index]):throw new ArgumentException("Invalid skin bone name index")).ToArray();
            (long,int,int) Element(int stream,int offset,int type){
                if(stream>=m.VertexStreamCount||stream>=m.VertexBufferStride.Length||stream>=m.VertexBufferOffset.Length)throw new ArgumentException("Invalid skin streams: "+layout);
                return ((long)m.VertexBufferOffset[stream]+offset,(int)m.VertexBufferStride[stream],type);
            }
            GarmentSkinning.Influence[][] weights;
            try{weights=GarmentSkinning.DecodeElements(vb,mesh.Points.Length,w.Select(e=>Element(e.Stream,e.Offset,e.Type)).ToArray(),i.Select(e=>Element(e.Stream,e.Offset,e.Type)).ToArray(),n);}
            catch(ArgumentException ex){throw new ArgumentException(ex.Message+" | "+layout);}
            mesh.SkinPalette=names;mesh.SkinWeights=weights;mesh.SkinStatus=$"{weights.Length} weighted vertices | {weights.SelectMany(x=>x).Select(x=>x.Bone).Distinct().Count()} used bones";
        }catch(Exception ex){mesh.SkinStatus=ex.Message;}
    }
}
