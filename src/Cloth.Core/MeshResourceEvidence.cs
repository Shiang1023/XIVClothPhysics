using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
namespace XIVClothPhysics;

public static class MeshResourceEvidence {
    public const int PrefixSize=256;
    // MDL file header 68 bytes, followed by fixed 17 x 8 byte declarations.
    // Candidate location of ModelData's string-table prefix; equality is metadata evidence only.
    public static byte[] FilePrefix(ReadOnlySpan<byte> data,int declarations){
        if(declarations<1||declarations>4096)throw new ArgumentException("Invalid declaration count");
        int offset=checked(68+136*declarations);
        if(offset+PrefixSize>data.Length)throw new ArgumentException("MDL metadata prefix outside file");
        var prefix=data.Slice(offset,PrefixSize);
        uint stringSize=BinaryPrimitives.ReadUInt32LittleEndian(prefix[4..]);
        if(BinaryPrimitives.ReadUInt16LittleEndian(prefix)==0||stringSize==0||stringSize>data.Length-offset-8)
            throw new ArgumentException("Invalid MDL string-table header");
        return prefix.ToArray();
    }
    public static string DecodeName(ReadOnlySpan<byte> bytes){
        if(bytes.Length<1||bytes.Length>1024||bytes.Contains((byte)0))throw new ArgumentException("Invalid resource name");
        var name=new UTF8Encoding(false,true).GetString(bytes);
        if(name.Any(char.IsControl))throw new ArgumentException("Control character in resource name");
        return name;
    }
    public static bool IsVanillaEquipmentPath(string path)=>Regex.IsMatch(path,@"^chara/equipment/e([0-9]{4})/model/c[0-9]{4}e\1_(met|top|glv|dwn|sho)\.mdl$");
    public static int MatchingBytes(ReadOnlySpan<byte> a,ReadOnlySpan<byte> b){
        if(a.Length!=PrefixSize||b.Length!=PrefixSize)throw new ArgumentException("Expected complete metadata prefixes");
        int count=0;for(int i=0;i<a.Length;i++)if(a[i]==b[i])count++;return count;
    }
}
