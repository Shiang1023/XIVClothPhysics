using System.Buffers.Binary;
namespace XIVClothPhysics;

// MDL v6 uses relative offsets in units of four bytes, then variable ushort palettes.
// Format cross-checked against TexTools xivModdingFramework Models/FileTypes/Mdl.cs.
// The preview reader intentionally does not interpret the trailing shape/neck/bounds metadata.
public static class LocalMdlMetadata {
    public readonly record struct Layout(int Header,int BoneStart,int BoneEnd,int BoneNames,int BoneTables);
    static ushort U16(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(o,2));
    static uint U32(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(o,4));
    public static Layout Locate(ReadOnlySpan<byte> b){
        LocalModelArchive.Preflight(b);
        int header=checked(68+136*U16(b,12)+8);
        header=checked(header+(int)U32(b,header-4));
        int meshes=U16(b,header+4),attributes=U16(b,header+6),subs=U16(b,header+8),
            mats=U16(b,header+10),names=U16(b,header+12),tables=U16(b,header+14),
            elements=U16(b,header+24),terrain=b[header+26],terrainSubs=U16(b,header+38);
        if(meshes<1||meshes>512||attributes>4096||subs>8192||mats>512||names>4096||tables>512||elements>1024||terrainSubs>8192)
            throw new ArgumentException("MDL metadata count limit");
        if(meshes>U16(b,12)||mats!=U16(b,14))throw new ArgumentException("MDL metadata/header count mismatch");
        int start=checked(header+56+32*elements+180+((b[header+27]&0x10)!=0?120:0)+
            36*meshes+4*attributes+20*terrain+16*subs+12*terrainSubs+4*mats+4*names);
        int bytes=U32(b,0)==0x01000006?checked(4*tables+2*U16(b,header+44)):checked(132*tables);
        int end=checked(start+bytes);
        uint first=uint.MaxValue;
        for(int l=0;l<b[64];l++)first=Math.Min(first,Math.Min(U32(b,16+4*l),U32(b,28+4*l)));
        if(start<header||end>first||end>b.Length)throw new ArgumentException("Bone table exceeds metadata boundary");
        return new(header,start,end,names,tables);
    }
    public static ushort[][] ReadPalettes(ReadOnlySpan<byte> block,int tables,int nameCount,bool v6){
        if(tables<0||tables>512||nameCount<0||nameCount>4096)throw new ArgumentException("Invalid palette counts");
        var result=new ushort[tables][];
        int directory=checked(tables*4);
        if(v6&&directory>block.Length||!v6&&block.Length!=132*tables)throw new ArgumentException("Truncated palette directory");
        for(int i=0;i<tables;i++){
            int off,count;
            if(v6){
                int entry=4*i;
                off=checked(entry+4*U16(block,entry));count=U16(block,entry+2);
                if(off<directory||off>block.Length||count>255||2L*count>block.Length-off)throw new ArgumentException("Invalid v6 palette range");
            }else{
                off=132*i;uint n=U32(block,off+128);if(n>64)throw new ArgumentException("Invalid v5 palette count");count=(int)n;
            }
            var palette=new ushort[count];
            for(int j=0;j<count;j++){
                ushort bone=U16(block,off+2*j);
                if(bone>=nameCount)throw new ArgumentException("Palette references unknown bone");
                palette[j]=bone;
            }
            result[i]=palette;
        }
        return result;
    }
}
