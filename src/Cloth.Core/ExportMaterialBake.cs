using System.Buffers.Binary;
using System.Numerics;
namespace XIVClothPhysics;

// 0.6.1: the colours the game computes while drawing, baked into plain
// textures Unity's standard shader can use.
//  - Gear (character shaders): colour-table rows picked per pixel by the
//    index texture (7.x "_id": R = row pair, G = blend inside the pair) or by
//    the normal map alpha (older materials: 16 rows), times "_base".
//  - Skin / face: "_base" times the character's skin colour.
//  - Hair, eyes: the character's colours.
//  - Normal maps: the game keeps X/Y in R/G and other data in B/A; Unity
//    wants a plain tangent-space normal.
public static class ExportMaterialBake {
    public sealed record ColorTable(Vector3[] Diffuse,int Width,bool Dawntrail);

    static ushort U16(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(o,2));
    static float Half(ReadOnlySpan<byte> b,int o)=>(float)BitConverter.UInt16BitsToHalf(U16(b,o));

    public static ColorTable? ReadColorTable(ReadOnlySpan<byte> mtrl){
        if(mtrl.Length<16)return null;
        int dataSet=U16(mtrl,6),stringSize=U16(mtrl,8),textures=mtrl[12],uvSets=mtrl[13],colorSets=mtrl[14],additional=mtrl[15];
        int strings=16+4*textures+4*uvSets+4*colorSets,extra=strings+stringSize,set=extra+additional;
        if(additional<1||set+dataSet>mtrl.Length||dataSet<512)return null;
        if((mtrl[extra]&0x4)==0)return null;
        int dims=additional>2?mtrl[extra+2]:0;
        int width=1<<(dims&0xF),height=1<<(dims>>4);
        if(dims==0||width*height*8>dataSet||width<4||height<16){
            (width,height)=dataSet>=2048?(8,32):(4,16);
        }
        var rows=new Vector3[height];
        for(int r=0;r<height;r++){
            int o=set+r*width*8;
            rows[r]=new(Clamp(Half(mtrl,o)),Clamp(Half(mtrl,o+2)),Clamp(Half(mtrl,o+4)));
        }
        return new(rows,width,height>=32);
    }
    static float Clamp(float v)=>float.IsFinite(v)?Math.Clamp(v,0,4):0;
    static float ToLinear(byte c){float v=c/255f;return MathF.Pow(v,2.2f);}
    static byte ToSrgb(float v)=>(byte)Math.Clamp((int)MathF.Round(MathF.Pow(Math.Clamp(v,0,1),1/2.2f)*255),0,255);

    // Nearest sample of another texture at the same UV.
    static int Sample(int x,int y,int w,int h,int ow,int oh)=>(Math.Min(oh-1,y*oh/h)*ow+Math.Min(ow-1,x*ow/w))*4;

    public static Vector3 TableColor(ColorTable t,byte r,byte g,byte normalAlpha,bool useIndex){
        if(t.Dawntrail&&useIndex){
            int pair=Math.Clamp((int)MathF.Round(r/17f),0,t.Diffuse.Length/2-1);
            return Vector3.Lerp(t.Diffuse[2*pair],t.Diffuse[2*pair+1],g/255f);
        }
        float f=Math.Clamp(normalAlpha/17f,0,t.Diffuse.Length-1);int r0=(int)MathF.Floor(f),r1=Math.Min(r0+1,t.Diffuse.Length-1);
        return Vector3.Lerp(t.Diffuse[r0],t.Diffuse[r1],f-r0);
    }
    public readonly record struct Image(int Width,int Height,byte[] Rgba);
    // Size: the base texture if there is one, else the index/normal texture.
    public static Image BakeTable(ColorTable table,Image? baseTex,Image? index,Image? normal){
        var size=baseTex??index??normal??throw new ArgumentException("No texture to bake on");
        int w=size.Width,h=size.Height;var o=new byte[w*h*4];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            byte ir=0,ig=0,na=255;
            if(index is {} id){int i=Sample(x,y,w,h,id.Width,id.Height);ir=id.Rgba[i];ig=id.Rgba[i+1];}
            if(normal is {} n){int i=Sample(x,y,w,h,n.Width,n.Height);na=n.Rgba[i+3];}
            var c=TableColor(table,ir,ig,na,index!=null);
            byte a=255;
            if(baseTex is {} b){int i=Sample(x,y,w,h,b.Width,b.Height);c*=new Vector3(ToLinear(b.Rgba[i]),ToLinear(b.Rgba[i+1]),ToLinear(b.Rgba[i+2]));a=b.Rgba[i+3];}
            int p=(y*w+x)*4;o[p]=ToSrgb(c.X);o[p+1]=ToSrgb(c.Y);o[p+2]=ToSrgb(c.Z);o[p+3]=a;
        }
        return new(w,h,o);
    }
    // Texture times a linear colour (skin).
    public static Image Tint(Image tex,Vector3 linear){
        var o=new byte[tex.Rgba.Length];
        for(int i=0;i+3<o.Length;i+=4){
            o[i]=ToSrgb(ToLinear(tex.Rgba[i])*linear.X);o[i+1]=ToSrgb(ToLinear(tex.Rgba[i+1])*linear.Y);o[i+2]=ToSrgb(ToLinear(tex.Rgba[i+2])*linear.Z);o[i+3]=255;
        }
        return new(tex.Width,tex.Height,o);
    }
    public static Image NormalForUnity(Image n){
        var o=new byte[n.Rgba.Length];
        for(int i=0;i+3<o.Length;i+=4){
            float x=n.Rgba[i]/255f*2-1,y=n.Rgba[i+1]/255f*2-1,z=MathF.Sqrt(MathF.Max(0,1-x*x-y*y));
            o[i]=n.Rgba[i];o[i+1]=n.Rgba[i+1];o[i+2]=(byte)Math.Clamp((int)MathF.Round((z*.5f+.5f)*255),0,255);o[i+3]=255;
        }
        return new(n.Width,n.Height,o);
    }
    public static Vector3 SrgbColor(Vector3 linear)=>new(MathF.Pow(Math.Clamp(linear.X,0,1),1/2.2f),MathF.Pow(Math.Clamp(linear.Y,0,1),1/2.2f),MathF.Pow(Math.Clamp(linear.Z,0,1),1/2.2f));
    // Unity reads a texture's import type from its .meta file next to it.
    public static string UnityNormalMeta(string fileName){
        var guid=Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("xivclothphysics/"+fileName))).ToLowerInvariant();
        return $"fileFormatVersion: 2\nguid: {guid}\nTextureImporter:\n  serializedVersion: 12\n  textureType: 1\n  sRGBTexture: 0\n";
    }
}
