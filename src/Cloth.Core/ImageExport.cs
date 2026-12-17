using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
namespace XIVClothPhysics;

// 0.6.0: texture files for the character export. PNG from decoded pixels;
// DDS (block-compressed data as stored in the game) when decoding is not
// available. Unity reads both.
public static class ImageExport {
    static readonly uint[] CrcTable=Enumerable.Range(0,256).Select(n=>{uint c=(uint)n;for(int k=0;k<8;k++)c=(c&1)!=0?0xEDB88320u^(c>>1):c>>1;return c;}).ToArray();
    static uint Crc(ReadOnlySpan<byte> a,ReadOnlySpan<byte> b){
        uint c=0xFFFFFFFFu;
        foreach(var x in a)c=CrcTable[(c^x)&0xFF]^(c>>8);
        foreach(var x in b)c=CrcTable[(c^x)&0xFF]^(c>>8);
        return c^0xFFFFFFFFu;
    }
    // rgba: width*height*4 bytes, top row first.
    public static byte[] Png(int width,int height,ReadOnlySpan<byte> rgba){
        if(width<1||height<1||rgba.Length!=checked(width*height*4))throw new ArgumentException("Invalid image size");
        using var ms=new MemoryStream();
        ms.Write([0x89,(byte)'P',(byte)'N',(byte)'G',0x0D,0x0A,0x1A,0x0A]);
        void Chunk(string type,ReadOnlySpan<byte> data){
            Span<byte> len=stackalloc byte[4];BinaryPrimitives.WriteUInt32BigEndian(len,(uint)data.Length);ms.Write(len);
            var t=Encoding.ASCII.GetBytes(type);ms.Write(t);ms.Write(data);
            Span<byte> crc=stackalloc byte[4];BinaryPrimitives.WriteUInt32BigEndian(crc,Crc(t,data));ms.Write(crc);
        }
        var ihdr=new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr,(uint)width);BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4),(uint)height);
        ihdr[8]=8;ihdr[9]=6;ihdr[10]=0;ihdr[11]=0;ihdr[12]=0;
        Chunk("IHDR",ihdr);
        using(var raw=new MemoryStream()){
            using(var z=new ZLibStream(raw,CompressionLevel.Fastest,true)){
                for(int y=0;y<height;y++){z.WriteByte(0);z.Write(rgba.Slice(y*width*4,width*4));}
            }
            Chunk("IDAT",raw.ToArray());
        }
        Chunk("IEND",[]);
        return ms.ToArray();
    }
    public static byte[] BgraToRgba(ReadOnlySpan<byte> bgra){
        var r=bgra.ToArray();
        for(int i=0;i+3<r.Length;i+=4)(r[i],r[i+2])=(r[i+2],r[i]);
        return r;
    }
    // DXGI formats used by the game's block-compressed textures.
    public enum Block{Bc1=71,Bc2=74,Bc3=77,Bc4=80,Bc5=83,Bc7=98}
    public static byte[] Dds(int width,int height,int mips,Block format,ReadOnlySpan<byte> data){
        if(width<1||height<1||mips<1)throw new ArgumentException("Invalid texture size");
        int blockBytes=format is Block.Bc1 or Block.Bc4?8:16;
        int linear=Math.Max(1,(width+3)/4)*Math.Max(1,(height+3)/4)*blockBytes;
        using var ms=new MemoryStream();using var w=new BinaryWriter(ms);
        w.Write(0x20534444u);   // "DDS "
        w.Write(124u);w.Write(0x1u|0x2u|0x4u|0x1000u|0x20000u|0x80000u);   // caps, height, width, pixelformat, mipcount, linearsize
        w.Write((uint)height);w.Write((uint)width);w.Write((uint)linear);w.Write(0u);w.Write((uint)mips);
        for(int i=0;i<11;i++)w.Write(0u);
        w.Write(32u);w.Write(0x4u);   // pixel format: FourCC
        w.Write(0x30315844u);   // "DX10"
        for(int i=0;i<5;i++)w.Write(0u);
        w.Write(0x1000u|(mips>1?0x400008u:0u));w.Write(0u);w.Write(0u);w.Write(0u);w.Write(0u);
        w.Write((uint)format);w.Write(3u);w.Write(0u);w.Write(1u);w.Write(0u);   // DX10: format, TEXTURE2D, misc, array 1, alpha unknown
        w.Write(data);
        return ms.ToArray();
    }
}
