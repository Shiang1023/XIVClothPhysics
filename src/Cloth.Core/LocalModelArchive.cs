using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
namespace XIVClothPhysics;

public sealed record LocalMdlChoice(string Group,string Option,string GamePath,string Entry);
public static class LocalModelArchive {
    public const int MaxMdlBytes=32*1024*1024;
    static string Normalize(string name){
        string value=name.Replace('\\','/');
        if(value.Length<1||value.Length>1024||value.StartsWith('/')||value.Contains(':')||
           value.Any(char.IsControl)||value.Split('/').Any(p=>p is "" or "." or ".."))
            throw new ArgumentException("Invalid archive path");
        return value;
    }
    static Dictionary<string,ZipArchiveEntry> Entries(ZipArchive zip){
        if(zip.Entries.Count>16384)throw new ArgumentException("Archive entry limit");
        var result=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach(var e in zip.Entries){
            if(e.FullName.EndsWith('/')||e.FullName.EndsWith('\\'))continue;
            if(!result.TryAdd(Normalize(e.FullName),e))throw new ArgumentException("Duplicate archive path");
        }
        return result;
    }
    static byte[] Read(ZipArchiveEntry entry,int limit){
        if(entry.Length<1||entry.Length>limit)throw new ArgumentException("Archive entry size limit");
        byte[] bytes=new byte[checked((int)entry.Length)];
        using var stream=entry.Open();stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1)throw new ArgumentException("Archive length mismatch");
        return bytes;
    }
    public static LocalMdlChoice[] Scan(ZipArchive zip){
        var entries=Entries(zip);var result=new List<LocalMdlChoice>();
        void Add(JsonElement node,string group,string option){
            if(!node.TryGetProperty("Files",out var files)||files.ValueKind!=JsonValueKind.Object)return;
            foreach(var p in files.EnumerateObject()){
                string path=p.Name.ToLowerInvariant();
                if(!MeshResourceEvidence.IsVanillaEquipmentPath(path)||p.Value.ValueKind!=JsonValueKind.String)continue;
                string entry=Normalize(p.Value.GetString()!);
                if(!entry.EndsWith(".mdl",StringComparison.OrdinalIgnoreCase)||!entries.ContainsKey(entry))continue;
                result.Add(new(group,option,path,entry));
                if(result.Count>2048)throw new ArgumentException("Too many MDL mappings");
            }
        }
        static string Label(JsonElement j,string fallback)=>j.TryGetProperty("Name",out var n)&&n.ValueKind==JsonValueKind.String?n.GetString()??fallback:fallback;
        foreach(var pair in entries.OrderBy(p=>p.Key,StringComparer.OrdinalIgnoreCase)){
            bool isDefault=pair.Key.Equals("default_mod.json",StringComparison.OrdinalIgnoreCase);
            if(!isDefault&&!(pair.Key.StartsWith("group_",StringComparison.OrdinalIgnoreCase)&&pair.Key.EndsWith(".json",StringComparison.OrdinalIgnoreCase)&&!pair.Key.Contains('/')))continue;
            var raw=Read(pair.Value,2*1024*1024);
            int offset=raw.Length>=3&&raw[0]==0xEF&&raw[1]==0xBB&&raw[2]==0xBF?3:0;
            using var doc=JsonDocument.Parse(raw.AsMemory(offset));var root=doc.RootElement;
            if(isDefault){Add(root,"Default","Default");continue;}
            if(!root.TryGetProperty("Options",out var options)||options.ValueKind!=JsonValueKind.Array)continue;
            foreach(var o in options.EnumerateArray())Add(o,Label(root,pair.Key),Label(o,"Unnamed option"));
        }
        return result.ToArray();
    }
    public static byte[] ReadModel(ZipArchive zip,LocalMdlChoice choice){
        if(!Scan(zip).Contains(choice))throw new ArgumentException("Archive mapping changed; rescan");
        var entries=Entries(zip);var bytes=Read(entries[choice.Entry],MaxMdlBytes);Preflight(bytes);return bytes;
    }
    // Bounded PC MDL header/declaration/string preflight before calling the installed Lumina parser.
    public static void Preflight(ReadOnlySpan<byte> b){
        if(b.Length<68||b.Length>MaxMdlBytes)throw new ArgumentException("Unsupported MDL size");
        uint version=BinaryPrimitives.ReadUInt32LittleEndian(b);
        if(version!=0x01000005&&version!=0x01000006)throw new ArgumentException("Unsupported MDL version");
        int declarations=BinaryPrimitives.ReadUInt16LittleEndian(b[12..]),lods=b[64];
        if(declarations<1||declarations>512||lods<1||lods>3)throw new ArgumentException("Unsupported declaration/LOD count");
        int strings=checked(68+136*declarations);
        if(strings+8>b.Length)throw new ArgumentException("Truncated declarations");
        for(int i=0;i<declarations;i++){
            bool ended=false;for(int j=0;j<17;j++)if(b[68+136*i+8*j]==255){ended=j>0;break;}
            if(!ended)throw new ArgumentException("Invalid declaration terminator");
        }
        uint stringSize=BinaryPrimitives.ReadUInt32LittleEndian(b[(strings+4)..]);
        long modelHeader=strings+8L+stringSize;
        if(stringSize>1024*1024||modelHeader+56>b.Length)throw new ArgumentException("Invalid string table");
        int header=(int)modelHeader;
        if(BinaryPrimitives.ReadUInt16LittleEndian(b[(header+4)..])>512)throw new ArgumentException("Mesh count limit");
        var ranges=new List<FileStreamRange>();
        for(int l=0;l<lods;l++){
            long vb=BinaryPrimitives.ReadUInt32LittleEndian(b[(16+4*l)..]),ib=BinaryPrimitives.ReadUInt32LittleEndian(b[(28+4*l)..]);
            long vs=BinaryPrimitives.ReadUInt32LittleEndian(b[(40+4*l)..]),iz=BinaryPrimitives.ReadUInt32LittleEndian(b[(52+4*l)..]);
            if(vb<modelHeader+56||ib<modelHeader+56||vs<=0||iz<=0)throw new ArgumentException("Invalid geometry region");
            ranges.Add(new(vb,vs));ranges.Add(new(ib,iz));
        }
        if(!StaticMeshLift.ValidDisjoint(ranges,b.Length))throw new ArgumentException("Geometry range outside MDL or overlapping");
    }
}
