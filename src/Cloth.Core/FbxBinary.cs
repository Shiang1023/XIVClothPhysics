using System.Text;
namespace XIVClothPhysics;

// 0.6.0: minimal binary FBX 7.4 writer (the format Unity, Blender and the
// Autodesk SDK read). A node is a name, a list of typed properties and child
// nodes; the writer fills in the byte offsets.
public sealed class FbxNode {
    public readonly string Name;
    public readonly List<object> Props=[];
    public readonly List<FbxNode> Children=[];
    public FbxNode(string name,params object[] props){Name=name;Props.AddRange(props);}
    public FbxNode Add(string name,params object[] props){var n=new FbxNode(name,props);Children.Add(n);return n;}
    public FbxNode Add(FbxNode node){Children.Add(node);return node;}
    // Properties70 entry: P: "name","type","label","flags",values...
    public FbxNode P(string name,string type,string label,string flags,params object[] values){
        var n=new FbxNode("P",name,type,label,flags);n.Props.AddRange(values);Children.Add(n);return n;
    }
}

public static class FbxBinary {
    public const uint Version=7400;
    // Fixed id/time pair the Blender exporter also uses; the footer id below matches them.
    public static readonly byte[] FileId=[0x28,0xb3,0x2a,0xeb,0xb6,0x24,0xcc,0xc2,0xbf,0xc8,0xb0,0x2a,0xa9,0x2b,0xfc,0xf1];
    public const string CreationTime="1970-01-01 10:00:00:000";
    static readonly byte[] FootId=[0xfa,0xbc,0xab,0x09,0xd0,0xc8,0xd4,0x66,0xb1,0x76,0xfb,0x83,0x1c,0xf7,0x26,0x7e];
    static readonly byte[] FootMagic=[0xf8,0x5a,0x8c,0x6a,0xde,0xf5,0xd9,0x7e,0xec,0xe9,0x0c,0xe3,0x75,0x8f,0x29,0x0b];
    const int NullRecord=13;

    public static byte[] Write(IEnumerable<FbxNode> top){
        using var ms=new MemoryStream();
        using(var w=new BinaryWriter(ms,Encoding.UTF8,true)){
            w.Write(Encoding.ASCII.GetBytes("Kaydara FBX Binary  "));w.Write((byte)0);w.Write((byte)0x1a);w.Write((byte)0);
            w.Write(Version);
            foreach(var node in top)WriteNode(w,node);
            w.Write(new byte[NullRecord]);
            w.Write(FootId);w.Write(new byte[4]);
            long ofs=ms.Position;int pad=(int)(((ofs+15)&~15L)-ofs);if(pad==0)pad=16;
            w.Write(new byte[pad]);
            w.Write(Version);w.Write(new byte[120]);w.Write(FootMagic);
        }
        return ms.ToArray();
    }
    static void WriteNode(BinaryWriter w,FbxNode n){
        var s=w.BaseStream;long start=s.Position;
        w.Write(0u);w.Write((uint)n.Props.Count);w.Write(0u);
        var name=Encoding.ASCII.GetBytes(n.Name);
        if(name.Length>255)throw new ArgumentException("FBX node name too long");
        w.Write((byte)name.Length);w.Write(name);
        long propStart=s.Position;
        foreach(var p in n.Props)WriteProp(w,p);
        long propEnd=s.Position;
        if(n.Children.Count>0){foreach(var c in n.Children)WriteNode(w,c);w.Write(new byte[NullRecord]);}
        else if(n.Props.Count==0)w.Write(new byte[NullRecord]);
        long end=s.Position;
        if(end>uint.MaxValue)throw new InvalidOperationException("FBX larger than 4 GB");
        s.Position=start;w.Write((uint)end);w.Write((uint)n.Props.Count);w.Write((uint)(propEnd-propStart));
        s.Position=end;
    }
    static void WriteProp(BinaryWriter w,object p){
        switch(p){
            case bool b:w.Write((byte)'C');w.Write((byte)(b?1:0));break;
            case short v:w.Write((byte)'Y');w.Write(v);break;
            case int v:w.Write((byte)'I');w.Write(v);break;
            case long v:w.Write((byte)'L');w.Write(v);break;
            case float v:w.Write((byte)'F');w.Write(v);break;
            case double v:w.Write((byte)'D');w.Write(v);break;
            case string v:{var b=Encoding.UTF8.GetBytes(v);w.Write((byte)'S');w.Write((uint)b.Length);w.Write(b);break;}
            case byte[] v:w.Write((byte)'R');w.Write((uint)v.Length);w.Write(v);break;
            case int[] v:Array(w,'i',v.Length,4,()=>{foreach(var x in v)w.Write(x);});break;
            case long[] v:Array(w,'l',v.Length,8,()=>{foreach(var x in v)w.Write(x);});break;
            case double[] v:Array(w,'d',v.Length,8,()=>{foreach(var x in v)w.Write(x);});break;
            case float[] v:Array(w,'f',v.Length,4,()=>{foreach(var x in v)w.Write(x);});break;
            case bool[] v:Array(w,'b',v.Length,1,()=>{foreach(var x in v)w.Write((byte)(x?1:0));});break;
            default:throw new ArgumentException("Unsupported FBX property "+p?.GetType().Name);
        }
    }
    static void Array(BinaryWriter w,char type,int count,int size,Action body){
        w.Write((byte)type);w.Write((uint)count);w.Write(0u);w.Write((uint)(count*size));body();
    }
}
