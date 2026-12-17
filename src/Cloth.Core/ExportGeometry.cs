using System.Buffers.Binary;
using System.Numerics;
namespace XIVClothPhysics;

// 0.6.0: vertex attributes, hidden parts and shape keys for the export, the
// way the game draws the model at the moment of export.
public static class ExportGeometry {
    // MDL vertex element types: 0 float1, 1 float2, 2 float3, 3 float4,
    // 5 ubyte4, 8 ubyte4 normalised, 13 half2, 14 half4.
    public static Vector4[] DecodeElement(ReadOnlySpan<byte> vb,long start,int stride,int offset,int count,int type){
        int width=type switch{0=>4,1=>8,2=>12,3=>16,5=>4,8=>4,13=>4,14=>8,_=>throw new NotSupportedException($"Vertex element type {type}")};
        if(count<1||stride<1||offset<0||offset+width>stride||start<0||start+(long)(count-1)*stride+offset+width>vb.Length)throw new ArgumentException("Vertex element range invalid");
        var r=new Vector4[count];
        for(int i=0;i<count;i++){
            var s=vb.Slice(checked((int)(start+(long)i*stride+offset)),width);
            r[i]=type switch{
                0=>new(F(s,0),0,0,0),1=>new(F(s,0),F(s,1),0,0),2=>new(F(s,0),F(s,1),F(s,2),0),3=>new(F(s,0),F(s,1),F(s,2),F(s,3)),
                5=>new(s[0],s[1],s[2],s[3]),8=>new(s[0]/255f,s[1]/255f,s[2]/255f,s[3]/255f),
                13=>new(H(s,0),H(s,1),0,0),_=>new(H(s,0),H(s,1),H(s,2),H(s,3))};
        }
        return r;
    }
    static float F(ReadOnlySpan<byte> s,int k)=>BinaryPrimitives.ReadSingleLittleEndian(s[(4*k)..]);
    static float H(ReadOnlySpan<byte> s,int k)=>(float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(s[(2*k)..]));
    public static Vector3[] Normals(Vector4[] raw,int type){
        var r=new Vector3[raw.Length];
        for(int i=0;i<raw.Length;i++){
            var v=type==8||type==5?new Vector3(raw[i].X,raw[i].Y,raw[i].Z)*(type==5?2/255f:2)-Vector3.One:new Vector3(raw[i].X,raw[i].Y,raw[i].Z);
            float l=v.Length();r[i]=l>1e-6f&&float.IsFinite(l)?v/l:Vector3.UnitY;
        }
        return r;
    }
    // The game samples textures with V down; FBX/Unity use V up.
    public static Vector2[] Uvs(Vector4[] raw)=>raw.Select(v=>new Vector2(float.IsFinite(v.X)?v.X:0,float.IsFinite(v.Y)?1-v.Y:0)).ToArray();

    // Submesh triangles drawn only when all their attributes are enabled on the
    // live model (e.g. body parts hidden under gloves or boots).
    public readonly record struct Submesh(int Start,int Count,uint AttributeMask);
    public static int[] VisibleTriangles(int[] indices,IReadOnlyList<Submesh> submeshes,uint enabled,out int hidden){
        hidden=0;if(submeshes.Count==0)return indices;
        var keep=new bool[indices.Length];var covered=new bool[indices.Length];
        foreach(var s in submeshes){
            if(s.Start<0||s.Count<0||s.Start+s.Count>indices.Length)continue;
            bool on=(s.AttributeMask&~enabled)==0;
            for(int i=s.Start;i<s.Start+s.Count;i++){covered[i]=true;keep[i]|=on;}
        }
        var result=new List<int>(indices.Length);
        for(int t=0;t+2<indices.Length;t+=3){
            bool show=!covered[t]||keep[t];
            if(show)result.AddRange([indices[t],indices[t+1],indices[t+2]]);else hidden++;
        }
        return result.ToArray();
    }
    // Shape keys: each value points one index of the mesh at a replacement vertex.
    public static int ApplyShape(int[] indices,IEnumerable<(int Index,int Vertex)> values,int vertexCount){
        int applied=0;
        foreach(var (index,vertex) in values){
            if(index<0||index>=indices.Length||vertex<0||vertex>=vertexCount)continue;
            indices[index]=vertex;applied++;
        }
        return applied;
    }
    // Drops vertices no remaining triangle uses.
    public static int[] Compact(int[] indices,int vertexCount,out int[] newIndices){
        var map=new int[vertexCount];Array.Fill(map,-1);var keep=new List<int>();
        newIndices=new int[indices.Length];
        for(int i=0;i<indices.Length;i++){
            int v=indices[i];
            if(map[v]<0){map[v]=keep.Count;keep.Add(v);}
            newIndices[i]=map[v];
        }
        return keep.ToArray();
    }
    public static T[] Pick<T>(T[] source,int[] keep)=>keep.Select(i=>source[i]).ToArray();
    public static string SafeName(string s){
        var chars=s.Select(c=>char.IsLetterOrDigit(c)||c is '_' or '-' or '.'?c:'_').ToArray();
        var r=new string(chars).Trim('_');return r.Length==0?"item":r;
    }
}

// 0.6.0: the MDL metadata tail after the bone tables (shape keys), which the
// local preview reader leaves out, and the material file's texture list.
public static class ExportFiles {
    public readonly record struct Shape(uint NameOffset,ushort[] MeshStart,ushort[] MeshCount);
    public readonly record struct ShapeMesh(uint IndexOffset,uint ValueCount,uint ValueOffset);
    public readonly record struct ShapeValue(ushort Index,ushort Vertex);
    public sealed record ShapeTable(Shape[] Shapes,ShapeMesh[] Meshes,ShapeValue[] Values);
    static ushort U16(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(o,2));
    static uint U32(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(o,4));
    // header: ModelHeader position (LocalMdlMetadata.Layout.Header); start: end of the bone tables.
    public static ShapeTable? ReadShapes(ReadOnlySpan<byte> b,int header,int start,int stringBytes,ICollection<uint> meshStarts){
        int shapes=U16(b,header+16),meshes=U16(b,header+18),values=U16(b,header+20);
        if(shapes==0)return new([],[],[]);
        if(shapes>1024||meshes>16384)return null;
        foreach(int pad in new[]{0,2}){
            int o=start+pad;long need=o+16L*shapes+12L*meshes+4L*values;
            if(need>b.Length)continue;
            var s=new Shape[shapes];var m=new ShapeMesh[meshes];var v=new ShapeValue[values];bool ok=true;
            for(int i=0;i<shapes&&ok;i++){
                int p=o+16*i;s[i]=new(U32(b,p),[U16(b,p+4),U16(b,p+6),U16(b,p+8)],[U16(b,p+10),U16(b,p+12),U16(b,p+14)]);
                ok=s[i].NameOffset<stringBytes&&s[i].MeshStart[0]+s[i].MeshCount[0]<=meshes;
            }
            int mo=o+16*shapes;
            for(int i=0;i<meshes&&ok;i++){
                int p=mo+12*i;m[i]=new(U32(b,p),U32(b,p+4),U32(b,p+8));
                ok=(long)m[i].ValueOffset+m[i].ValueCount<=values&&meshStarts.Contains(m[i].IndexOffset);
            }
            if(!ok)continue;
            int vo=mo+12*meshes;
            for(int i=0;i<values;i++)v[i]=new(U16(b,vo+4*i),U16(b,vo+4*i+2));
            return new(s,m,v);
        }
        return null;
    }
    // .mtrl: header, then texture offsets into the string table.
    public static (string Shader,string[] Textures) ReadMaterial(ReadOnlySpan<byte> b){
        if(b.Length<16)throw new ArgumentException("Material too small");
        int stringSize=U16(b,8),shaderOffset=U16(b,10),textures=b[12],uvSets=b[13],colorSets=b[14];
        int strings=16+4*textures+4*uvSets+4*colorSets;
        if(strings+stringSize>b.Length)throw new ArgumentException("Material string table out of range");
        var table=b.Slice(strings,stringSize);
        var list=new string[textures];
        for(int i=0;i<textures;i++)list[i]=CString(table,U16(b,16+4*i));
        return (CString(table,shaderOffset),list);
    }
    static string CString(ReadOnlySpan<byte> table,int o){
        if(o<0||o>=table.Length)return "";
        int e=table[o..].IndexOf((byte)0);
        return System.Text.Encoding.UTF8.GetString(e<0?table[o..]:table.Slice(o,e));
    }
    public enum TextureRole{Other,Diffuse,Normal}
    public static TextureRole Role(string path){
        var n=Path.GetFileNameWithoutExtension(path.Replace('\\','/')).ToLowerInvariant();
        if(n.EndsWith("_d")||n.EndsWith("_base")||n.EndsWith("_diff")||n.EndsWith("_diffuse"))return TextureRole.Diffuse;
        if(n.EndsWith("_n")||n.EndsWith("_norm")||n.EndsWith("_normal"))return TextureRole.Normal;
        return TextureRole.Other;
    }
    // .tex header (80 bytes): format at 4, width 8, height 10, mip count at 14.
    public readonly record struct TexHeader(uint Format,int Width,int Height,int Mips);
    public static TexHeader ReadTexHeader(ReadOnlySpan<byte> b){
        if(b.Length<80)throw new ArgumentException("Texture too small");
        return new(U32(b,4),U16(b,8),U16(b,10),Math.Max(1,b[14]&0x7F));
    }
    public static ImageExport.Block? BlockFormat(uint format)=>format switch{
        0x3420=>ImageExport.Block.Bc1,0x3430=>ImageExport.Block.Bc2,0x3431=>ImageExport.Block.Bc3,
        0x6120=>ImageExport.Block.Bc4,0x6230=>ImageExport.Block.Bc5,0x6432=>ImageExport.Block.Bc7,_=>null};
    public const uint Bgra8=0x1450;
}
