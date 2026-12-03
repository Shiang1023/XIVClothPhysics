using System.Buffers.Binary;
using System.Numerics;
namespace XIVClothPhysics;

// No dependencies on the game or renderer. Offsets are relative to the supplied buffer.
public static class MeshGeometry {
    public const int MaxVertices=150000, MaxIndices=900000;
    public static Vector3[] DecodePositions(ReadOnlySpan<byte> bytes,long start,int stride,int offset,int count,int type){
        int width=type switch{2=>12,3=>16,14=>8,_=>throw new NotSupportedException($"Position type {type}")};
        if(count<1||count>MaxVertices||start<0||stride<1||offset<0||offset+width>stride||
            start+(long)(count-1)*stride+offset+width>bytes.Length)throw new ArgumentException("Vertex range invalid");
        var result=new Vector3[count];
        for(int i=0;i<count;i++){
            var v=bytes.Slice(checked((int)(start+(long)i*stride+offset)),width);
            float ReadComponent(ReadOnlySpan<byte> s)=>type==14?(float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(s)):BinaryPrimitives.ReadSingleLittleEndian(s);
            int step=type==14?2:4;
            var p=new Vector3(ReadComponent(v),ReadComponent(v[step..]),ReadComponent(v[(step*2)..]));
            if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||p.LengthSquared()>10000)throw new ArgumentException("Invalid vertex position");
            result[i]=p;
        }
        return result;
    }
    public static int[] DecodeIndices(ReadOnlySpan<byte> bytes,long start,int count,int vertices){
        if(start<0||count<3||count>MaxIndices||count%3!=0||vertices<1||start+2L*count>bytes.Length)throw new ArgumentException("Index range invalid");
        var result=new int[count];
        for(int i=0;i<count;i++){int index=BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(checked((int)(start+2L*i)),2));if(index>=vertices)throw new ArgumentException("Index outside mesh");result[i]=index;}
        return result;
    }
    public static Vector3 Deform(Vector3 rest,float low,float high,float amplitude,int mode,float phase){
        float w=Math.Clamp((high-rest.Y)/Math.Max(high-low,.0001f),0,1);
        return mode switch{
            1=>rest+new Vector3(0,0,MathF.Sin(rest.X*18+phase)*amplitude*w),
            2=>rest+new Vector3(0,amplitude*w,0),
            3=>rest+new Vector3(rest.X*amplitude*3*w,0,rest.Z*amplitude*3*w),
            _=>rest};
    }
}
