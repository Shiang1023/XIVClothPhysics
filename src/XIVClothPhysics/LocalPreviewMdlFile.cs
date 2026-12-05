using Lumina.Data.Files;
using Lumina.Data.Parsing;
using Lumina.Extensions;
namespace XIVClothPhysics;

// Loaded by GameData.GetFileFromDisk<T>; original Data and offsets are kept intact.
// Only the metadata needed for local mesh preview is populated. Never use for export.
public sealed class LocalPreviewMdlFile : MdlFile {
    public override void LoadFile(){
        var layout=LocalMdlMetadata.Locate(Data);
        bool little=Reader.IsLittleEndian;
        Reader.IsLittleEndian=BitConverter.IsLittleEndian;
        try{
            FileHeader=MdlStructs.ModelFileHeader.Read(Reader);
            VertexDeclarations=new MdlStructs.VertexDeclarationStruct[FileHeader.VertexDeclarationCount];
            for(int i=0;i<VertexDeclarations.Length;i++)VertexDeclarations[i]=MdlStructs.VertexDeclarationStruct.Read(Reader);
            StringCount=Reader.ReadUInt16();Reader.ReadUInt16();
            Strings=Reader.ReadBytes(checked((int)Reader.ReadUInt32()));
            if(Reader.BaseStream.Position!=layout.Header)throw new ArgumentException("Local MDL header position mismatch");
            ModelHeader=Reader.ReadStructure<MdlStructs.ModelHeader>();
            ElementIds=new MdlStructs.ElementIdStruct[ModelHeader.ElementIdCount];
            for(int i=0;i<ElementIds.Length;i++)ElementIds[i]=MdlStructs.ElementIdStruct.Read(Reader);
            Lods=Reader.ReadStructuresAsArray<MdlStructs.LodStruct>(3);
            ExtraLods=ModelHeader.ExtraLodEnabled?Reader.ReadStructuresAsArray<MdlStructs.ExtraLodStruct>(3):[];
            Meshes=new MdlStructs.MeshStruct[ModelHeader.MeshCount];
            for(int i=0;i<Meshes.Length;i++)Meshes[i]=MdlStructs.MeshStruct.Read(Reader);
            AttributeNameOffsets=Reader.ReadUInt32Array(ModelHeader.AttributeCount);
            TerrainShadowMeshes=Reader.ReadStructuresAsArray<MdlStructs.TerrainShadowMeshStruct>(ModelHeader.TerrainShadowMeshCount);
            Submeshes=Reader.ReadStructuresAsArray<MdlStructs.SubmeshStruct>(ModelHeader.SubmeshCount);
            TerrainShadowSubmeshes=Reader.ReadStructuresAsArray<MdlStructs.TerrainShadowSubmeshStruct>(ModelHeader.TerrainShadowSubmeshCount);
            MaterialNameOffsets=Reader.ReadUInt32Array(ModelHeader.MaterialCount);
            BoneNameOffsets=Reader.ReadUInt32Array(ModelHeader.BoneCount);
            if(Reader.BaseStream.Position!=layout.BoneStart||BoneNameOffsets.Length!=layout.BoneNames||ModelHeader.BoneTableCount!=layout.BoneTables)
                throw new ArgumentException("Local MDL metadata layout mismatch");
            var palettes=LocalMdlMetadata.ReadPalettes(Data.AsSpan(layout.BoneStart,layout.BoneEnd-layout.BoneStart),layout.BoneTables,layout.BoneNames,FileHeader.Version==0x01000006);
            BoneTables=palettes.Select(p=>new MdlStructs.BoneTableStruct{BoneIndex=p,BoneCount=checked((byte)p.Length)}).ToArray();
            // Unparsed tail is intentionally not represented as supported shape data.
            Shapes=[];ShapeMeshes=[];ShapeValues=[];SubmeshBoneMap=[];BoneBoundingBoxes=[];
        }finally{Reader.IsLittleEndian=little;}
    }
}
