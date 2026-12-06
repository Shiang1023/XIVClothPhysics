using System.Numerics;
namespace XIVClothPhysics;

// C1: owned post-skin replay packet. No native resource addresses or writes.
// Baseline and simulated positions share the sampled pelvis-local pose;
// preserve each render seam's original offset from the welded particle.
public sealed class ClothRenderClip {
    public const int FrameLimit=40;
    public readonly int[] Indices;
    public readonly bool[] Movable;
    public sealed record Frame(float Time,Vector3[] Baseline,Vector3[] Solved);
    readonly List<Frame> frames=new();
    public int Count=>frames.Count;
    public ClothRenderClip(int[] indices,bool[] movable){
        if(movable.Length<3||movable.Length>GarmentXpbd.MaxNodes||!movable.Any(x=>x)||
           indices.Length<3||indices.Length>GarmentXpbd.MaxFaces*3||indices.Length%3!=0||
           indices.Any(i=>i<0||i>=movable.Length))throw new ArgumentException("Invalid cloth render topology");
        Indices=(int[])indices.Clone();Movable=(bool[])movable.Clone();
    }
    static bool Valid(Vector3 p)=>float.IsFinite(p.LengthSquared())&&p.LengthSquared()<100;
    public void Add(float time,Vector3[] baseline,Vector3[] skinNodes,Vector3[] solvedNodes,int[] map,Quaternion orientation){
        if(Count>=FrameLimit||!float.IsFinite(time)||time<0||time>10||
           Count>0&&time<=frames[^1].Time||baseline.Length!=Movable.Length||map.Length!=Movable.Length||
           skinNodes.Length!=solvedNodes.Length||MathF.Abs(orientation.LengthSquared()-1)>.01f||
           !float.IsFinite(orientation.LengthSquared()))throw new ArgumentException("Invalid cloth render frame");
        var a=new Vector3[baseline.Length];var b=new Vector3[a.Length];
        for(int i=0;i<a.Length;i++){
            int j=map[i];if(j<0||j>=skinNodes.Length||!Valid(baseline[i])||!Valid(skinNodes[j])||!Valid(solvedNodes[j]))throw new ArgumentException("Invalid render mapping");
            a[i]=Vector3.Transform(baseline[i],orientation);
            var delta=solvedNodes[j]-skinNodes[j];
            if(Movable[i]&&delta.LengthSquared()>1)throw new ArgumentException("Deformation exceeds 1m replay guard");
            b[i]=Movable[i]?Vector3.Transform(baseline[i]+delta,orientation):a[i];
            if(!Valid(a[i])||!Valid(b[i]))throw new ArgumentException("Invalid replay position");
        }
        frames.Add(new(time,a,b));
    }
    // Fixed little-endian layout, no original asset bytes, bone names or native addresses.
    public void Write(Stream output){
        if(Count<2)throw new InvalidOperationException("At least two frames required");
        using var w=new BinaryWriter(output,System.Text.Encoding.UTF8,true);
        w.Write(0x314C4343u);w.Write(Movable.Length);w.Write(Indices.Length);w.Write(Count);
        foreach(int index in Indices)w.Write((ushort)index);
        foreach(bool m in Movable)w.Write((byte)(m?1:0));
        foreach(var f in frames){
            w.Write(f.Time);
            foreach(var v in f.Baseline){w.Write(v.X);w.Write(v.Y);w.Write(v.Z);}
            foreach(var v in f.Solved){w.Write(v.X);w.Write(v.Y);w.Write(v.Z);}
        }
    }
}
