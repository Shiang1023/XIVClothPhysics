using System.Buffers.Binary;
using System.Numerics;
using System.Text;
namespace XIVClothPhysics;

// 0.5.48: chara/xls/boneDeformer/human.pbd. Equipment that has no model for
// the actor's race (e.g. a c0201 skirt on an Au Ra c1401) is reshaped by the
// game with per-bone "pre-bone deformer" matrices before skinning. Without
// them the CPU skin (and therefore the physics) is offset from the real skirt.
// Layout (physis/ironworks): u32 count; items[count] {u16 bodyId, u16 link,
// i32 offset, f32 scale}; links[count] {i16 parent, i16 firstChild,
// i16 nextSibling, u16 item}; at offset: u32 bones, u16 nameOffsets[bones]
// (relative to offset), pad to 4, f32[12] per bone.
public sealed class RacialDeformer {
    public readonly record struct Item(ushort BodyId,ushort Link,int Offset,float Scale);
    public readonly record struct LinkData(short Parent,short FirstChild,short NextSibling,ushort Item);
    public readonly Item[] Items;public readonly LinkData[] Links;
    readonly Dictionary<string,float[]>?[] bones;
    RacialDeformer(Item[] items,LinkData[] links,Dictionary<string,float[]>?[] bones){Items=items;Links=links;this.bones=bones;}
    public static RacialDeformer Parse(ReadOnlySpan<byte> data){
        if(data.Length<4)throw new ArgumentException("PBD too short");
        int count=BinaryPrimitives.ReadInt32LittleEndian(data);
        if(count<1||count>512||4+count*20>data.Length)throw new ArgumentException("PBD entry count");
        var items=new Item[count];var links=new LinkData[count];
        for(int i=0;i<count;i++){
            var s=data.Slice(4+i*12,12);
            items[i]=new(BinaryPrimitives.ReadUInt16LittleEndian(s),BinaryPrimitives.ReadUInt16LittleEndian(s[2..]),BinaryPrimitives.ReadInt32LittleEndian(s[4..]),BinaryPrimitives.ReadSingleLittleEndian(s[8..]));
        }
        int linkStart=4+count*12;
        for(int i=0;i<count;i++){
            var s=data.Slice(linkStart+i*8,8);
            links[i]=new(BinaryPrimitives.ReadInt16LittleEndian(s),BinaryPrimitives.ReadInt16LittleEndian(s[2..]),BinaryPrimitives.ReadInt16LittleEndian(s[4..]),BinaryPrimitives.ReadUInt16LittleEndian(s[6..]));
        }
        var deformers=new Dictionary<string,float[]>?[count];
        for(int i=0;i<count;i++){
            int at=items[i].Offset;
            if(at<=0)continue;
            if(at+4>data.Length)throw new ArgumentException("PBD deformer offset");
            int n=BinaryPrimitives.ReadInt32LittleEndian(data[at..]);
            if(n<0||n>2048)throw new ArgumentException("PBD bone count");
            int matrices=at+4+2*n;if((n&1)!=0)matrices+=2;
            if(matrices+48L*n>data.Length)throw new ArgumentException("PBD matrices out of range");
            var map=new Dictionary<string,float[]>(StringComparer.Ordinal);
            for(int b=0;b<n;b++){
                int name=at+BinaryPrimitives.ReadUInt16LittleEndian(data[(at+4+2*b)..]);
                if(name>=data.Length)throw new ArgumentException("PBD bone name offset");
                int end=data[name..].IndexOf((byte)0);if(end<1)continue;
                var m=new float[12];
                for(int k=0;k<12;k++)m[k]=BinaryPrimitives.ReadSingleLittleEndian(data[(matrices+48*b+4*k)..]);
                map[Encoding.ASCII.GetString(data.Slice(name,end))]=m;
            }
            deformers[i]=map;
        }
        return new(items,links,deformers);
    }
    // Deformer items from the model race's child down to the actor race (apply
    // in this order). Null when the model race is not an ancestor of the actor race.
    public List<int>? Path(int modelRace,int actorRace){
        if(modelRace==actorRace)return [];
        int cur=Array.FindIndex(Items,x=>x.BodyId==actorRace);
        var steps=new List<int>();
        for(int guard=0;cur>=0&&guard<64;guard++){
            if(Items[cur].BodyId==modelRace){steps.Reverse();return steps;}
            steps.Add(cur);
            int link=Items[cur].Link;if(link>=Links.Length)return null;
            int parent=Links[link].Parent;if(parent<0||parent>=Links.Length)return null;
            cur=Links[parent].Item;if(cur>=Items.Length)return null;
        }
        return null;
    }
    // 0.5.55: UV-seam duplicates share a position but not always identical
    // weights, so deforming them separately splits the seam and the solver
    // (which welds exact positions) gets a torn, crumpling mesh. Vertices that
    // coincide before deformation are given their common average after it.
    public static Vector3[] KeepCoincident(Vector3[] original,Vector3[] deformed){
        if(original.Length!=deformed.Length)throw new ArgumentException("Point count mismatch");
        var result=(Vector3[])deformed.Clone();
        foreach(var group in Enumerable.Range(0,original.Length).GroupBy(i=>original[i])){
            if(!group.Skip(1).Any())continue;
            var sum=Vector3.Zero;int n=0;foreach(int i in group){sum+=deformed[i];n++;}
            var mean=sum/n;foreach(int i in group)result[i]=mean;
        }
        return result;
    }
    // 12 floats as 3 rows of [linear | translation] (column vectors) -> System.Numerics row-vector matrix.
    public static Matrix4x4 ToMatrix(float[] d,bool rowsWithTranslation)=>rowsWithTranslation
        ?new(d[0],d[4],d[8],0,d[1],d[5],d[9],0,d[2],d[6],d[10],0,d[3],d[7],d[11],1)
        :new(d[0],d[1],d[2],0,d[3],d[4],d[5],0,d[6],d[7],d[8],0,d[9],d[10],d[11],1);
    // The matrices are close to identity; pick the reading whose diagonal is nearer 1.
    public static bool DetectRowsWithTranslation(IEnumerable<float[]> matrices){
        double a=0,b=0;
        foreach(var d in matrices){a+=Math.Abs(d[5]-1)+Math.Abs(d[10]-1)+Math.Abs(d[4])+Math.Abs(d[8]);b+=Math.Abs(d[4]-1)+Math.Abs(d[8]-1)+Math.Abs(d[5])+Math.Abs(d[10]);}
        return a<=b;
    }
    // Per-bone composite matrix (row-vector: bind * D, then skinning) for every
    // named bone. A bone the deformer step does not list uses its nearest
    // listed ancestor, as the game does.
    public Dictionary<string,Matrix4x4>? Compose(int modelRace,int actorRace,IReadOnlyList<string> boneNames,Func<string,string?> parentOf,out string status,bool inheritParent=true){
        var path=Path(modelRace,actorRace);
        if(path==null){status=$"c{modelRace:D4} is not a deformer ancestor of c{actorRace:D4}";return null;}
        if(path.Count==0){status=$"model race c{modelRace:D4} = actor race, no deformation";return null;}
        var steps=path.Select(i=>bones[i]).Where(x=>x!=null).Select(x=>x!).ToList();
        if(steps.Count==0){status="deformer path has no matrices";return null;}
        bool rows=DetectRowsWithTranslation(steps.SelectMany(s=>s.Values));
        var result=new Dictionary<string,Matrix4x4>(StringComparer.Ordinal);float worst=0;int inherited=0;
        foreach(var bone in boneNames){
            var m=Matrix4x4.Identity;
            foreach(var step in steps){
                string? at=bone;int guard=0;
                while(inheritParent&&at!=null&&!step.ContainsKey(at)&&guard++<256)at=parentOf(at);
                if(at!=null&&step.TryGetValue(at,out var d))m*=ToMatrix(d,rows);
            }
            if(steps.Any(s=>!s.ContainsKey(bone))&&!m.IsIdentity)inherited++;
            result[bone]=m;worst=Math.Max(worst,new Vector3(m.M41,m.M42,m.M43).Length());
        }
        status=$"c{modelRace:D4} -> c{actorRace:D4}: {steps.Count} step(s), {steps.Sum(s=>s.Count)} bone matrices, layout {(rows?"3x4 rows":"4x3 rows")}, {inherited} bones use a parent's matrix, max shift {worst*100:F1} cm";
        return result;
    }
}
