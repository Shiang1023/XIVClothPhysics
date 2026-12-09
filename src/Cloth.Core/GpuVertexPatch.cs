using System.Buffers.Binary;
using System.Numerics;
namespace XIVClothPhysics;

// P3 (0.5.46): CPU side of writing positions straight into the GPU vertex
// buffer of one LOD. The game's buffer mirrors the MDL LOD vertex data, padded
// to a multiple of 128 bytes (probe: 30888 -> 30976, 10000 -> 10112).
public static class GpuVertexPatch {
    public static uint Aligned(uint size)=>(size+127u)&~127u;
    public static bool MatchesLod(uint byteWidth,uint mdlSize)=>mdlSize>0&&(byteWidth==mdlSize||byteWidth==Aligned(mdlSize));
    // First differing byte in [0, mdl.Length), -1 if the GPU copy holds the MDL data.
    public static int FirstMismatch(ReadOnlySpan<byte> gpu,ReadOnlySpan<byte> mdl){
        if(gpu.Length<mdl.Length)return Math.Max(0,gpu.Length);
        for(int i=0;i<mdl.Length;i++)if(gpu[i]!=mdl[i])return i;
        return -1;
    }
    // Writes bind-space positions (type 2 = Float3, 14 = Half4 keeping W)
    // at vertexOffset + i*stride + positionOffset, LOD-buffer relative.
    // Only vertices with write[i] (or all, when null) are touched.
    public static int WritePositions(Span<byte> buffer,int vertexOffset,int stride,int positionOffset,int type,Vector3[] positions,bool[]? write=null){
        int width=type switch{2=>4,14=>2,_=>0};
        if(width==0)throw new ArgumentException("Unsupported position type "+type);
        if(vertexOffset<0||positionOffset<0||stride<3*width||positionOffset+3*width>stride||positions.Length==0||
           write!=null&&write.Length!=positions.Length||(long)vertexOffset+(long)(positions.Length-1)*stride+positionOffset+3*width>buffer.Length)
            throw new ArgumentException("Position stream outside the GPU buffer");
        int changed=0;
        for(int i=0;i<positions.Length;i++){
            if(write!=null&&!write[i])continue;
            var p=positions[i];
            if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||p.LengthSquared()>10000)throw new ArgumentException("Invalid position");
            var dst=buffer.Slice(vertexOffset+i*stride+positionOffset,3*width);
            for(int axis=0;axis<3;axis++){
                if(width==2)BinaryPrimitives.WriteUInt16LittleEndian(dst[(axis*2)..],BitConverter.HalfToUInt16Bits((Half)p[axis]));
                else BinaryPrimitives.WriteSingleLittleEndian(dst[(axis*4)..],p[axis]);
            }
            changed++;
        }
        return changed;
    }
    public static Vector3 ReadPosition(ReadOnlySpan<byte> buffer,int vertexOffset,int stride,int positionOffset,int type,int index){
        int at=vertexOffset+index*stride+positionOffset;
        if(type==14)return new((float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(buffer[at..])),
            (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(buffer[(at+2)..])),
            (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(buffer[(at+4)..])));
        if(type==2)return new(BinaryPrimitives.ReadSingleLittleEndian(buffer[at..]),BinaryPrimitives.ReadSingleLittleEndian(buffer[(at+4)..]),BinaryPrimitives.ReadSingleLittleEndian(buffer[(at+8)..]));
        throw new ArgumentException("Unsupported position type "+type);
    }
    // Visible test shape: masked vertices pushed out horizontally from the
    // cloth's vertical axis, nothing at the top of the cloth, full amount at the hem.
    public static Vector3[] Flare(Vector3[] points,bool[] mask,float amount){
        if(points.Length!=mask.Length)throw new ArgumentException("Mask mismatch");
        var result=(Vector3[])points.Clone();
        float top=float.MinValue,bottom=float.MaxValue;var center=Vector2.Zero;int n=0;
        for(int i=0;i<points.Length;i++)if(mask[i]){top=Math.Max(top,points[i].Y);bottom=Math.Min(bottom,points[i].Y);center+=new Vector2(points[i].X,points[i].Z);n++;}
        if(n==0)return result;
        center/=n;float height=Math.Max(top-bottom,.01f);
        for(int i=0;i<points.Length;i++){
            if(!mask[i])continue;
            var radial=new Vector2(points[i].X,points[i].Z)-center;float length=radial.Length();
            if(length<1e-4f)continue;
            float t=Math.Clamp((top-points[i].Y)/height,0,1);
            var push=radial/length*(amount*t);
            result[i]+=new Vector3(push.X,0,push.Y);
        }
        return result;
    }
}
