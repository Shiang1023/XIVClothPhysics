using System.Buffers.Binary;
using System.Security.Cryptography;
namespace XIVClothPhysics;

// File-side position evidence in index order, including half4/float4 fourth component.
// No float conversion, no game addresses, no assumption that runtime positions match.
public static class IndexedPositionEvidence {
    public static int Width(int type)=>type switch{2=>12,3=>16,14=>8,_=>0};
    public static string Fingerprint(ReadOnlySpan<byte> vertices,ReadOnlySpan<byte> indices,long streamOffset,int stride,int offset,int type,int vertexCount){
        int width=Width(type);
        if(width==0||vertexCount<1||vertexCount>MeshGeometry.MaxVertices||streamOffset<0||stride<width||offset<0||offset>stride-width||
            indices.Length<2||indices.Length%2!=0||indices.Length/2>MeshGeometry.MaxIndices||
            streamOffset>vertices.Length||(long)(vertexCount-1)*stride+offset+width>vertices.Length-streamOffset)
            throw new ArgumentException("Invalid position evidence range");
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for(int i=0;i<indices.Length;i+=2){
            int index=BinaryPrimitives.ReadUInt16LittleEndian(indices[i..]);
            if(index>=vertexCount)throw new ArgumentException("Index outside file mesh");
            int start=checked((int)(streamOffset+(long)index*stride+offset));
            hash.AppendData(vertices.Slice(start,width));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
