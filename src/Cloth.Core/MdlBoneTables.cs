namespace XIVClothPhysics;

// 0.5.38: MDL V6 (Dawntrail) stores variable-length bone tables, but the
// Lumina in the API13 SDK always parses the V5 layout (64 fixed indices + count),
// which yields garbage palettes ("Invalid skin bone name index") for current
// vanilla models. This re-reads them from the raw file bytes.
public static class MdlBoneTables {
    public const int FileHeaderSize=68,VertexDeclarationSize=136,ModelHeaderSize=56,ElementIdSize=32,LodSize=60,ExtraLodSize=40,
        MeshSize=36,TerrainShadowMeshSize=20,SubmeshSize=16,TerrainShadowSubmeshSize=12;
    public static bool IsV6(uint version)=>(version&0xFF)==6;
    // Byte offset of the bone-name offset array; the bone tables follow it.
    public static long BoneNameOffsetPosition(int vertexDeclarations,int stringBytes,int elementIds,bool extraLod,int meshes,int attributes,
        int terrainShadowMeshes,int submeshes,int terrainShadowSubmeshes,int materials){
        long p=FileHeaderSize+(long)vertexDeclarations*VertexDeclarationSize+8+stringBytes+ModelHeaderSize;
        p+=(long)elementIds*ElementIdSize+3L*LodSize+(extraLod?3L*ExtraLodSize:0)+(long)meshes*MeshSize+4L*attributes;
        p+=(long)terrainShadowMeshes*TerrainShadowMeshSize+(long)submeshes*SubmeshSize+(long)terrainShadowSubmeshes*TerrainShadowSubmeshSize+4L*materials;
        return p;
    }
    // V6 layout: tableCount x {ushort offset, ushort count}, then ushort bone
    // indices. The offset unit/base is not documented here, so the candidate
    // readings are tried in order and the first fully valid one is used.
    public static int[][]? ReadV6(ReadOnlySpan<byte> data,long tablesStart,int tableCount,int boneCount,out string layout){
        layout="none";
        if(tableCount<0||tableCount>256||tablesStart<0||tablesStart+4L*tableCount>data.Length)return null;
        var offset=new int[tableCount];var count=new int[tableCount];
        for(int t=0;t<tableCount;t++){
            int at=checked((int)(tablesStart+4L*t));
            offset[t]=BitConverter.ToUInt16(data.Slice(at,2));count[t]=BitConverter.ToUInt16(data.Slice(at+2,2));
            if(count[t]>256)return null;
        }
        long dataStart=tablesStart+4L*tableCount;
        int[][]? Try(Func<int,long> start){
            var result=new int[tableCount][];
            for(int t=0;t<tableCount;t++){
                long s=start(t);if(s<dataStart||s+2L*count[t]>data.Length)return null;
                result[t]=new int[count[t]];
                for(int k=0;k<count[t];k++){int v=BitConverter.ToUInt16(data.Slice(checked((int)(s+2L*k)),2));if(v>=boneCount)return null;result[t][k]=v;}
            }
            return result;
        }
        // A: offset in 4-byte units from the end of the header array (after headers).
        if(Try(t=>dataStart+4L*offset[t]) is {} a){layout="v6 offset*4 after headers";return a;}
        // B: offset in 2-byte (ushort) units from the end of the header array.
        if(Try(t=>dataStart+2L*offset[t]) is {} b){layout="v6 offset*2 after headers";return b;}
        // C: offset in 4-byte units from the start of its own header entry.
        if(Try(t=>tablesStart+4L*t+4L*offset[t]) is {} c){layout="v6 offset*4 from entry";return c;}
        // D: sequential, each table padded to 4 bytes.
        long seq=dataStart;var starts=new long[tableCount];
        for(int t=0;t<tableCount;t++){starts[t]=seq;seq+=(2L*count[t]+3)&~3L;}
        if(Try(t=>starts[t]) is {} d){layout="v6 sequential";return d;}
        return null;
    }
}
