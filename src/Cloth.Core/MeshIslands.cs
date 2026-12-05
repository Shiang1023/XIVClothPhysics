using System.Numerics;
namespace XIVClothPhysics;

// Deterministic islands from shared indices; optional exact-position seam welding.
// Coincident independent layers may merge; no automatic garment semantics.
public sealed record MeshIsland(int Id,int[] Vertices,int[] Indices);
public static class MeshIslands {
    public static MeshIsland[] Build(Vector3[] points,int[] indices,bool weldExact=true){
        if(points.Length<1||points.Length>MeshGeometry.MaxVertices||indices.Length<3||indices.Length>MeshGeometry.MaxIndices||indices.Length%3!=0)
            throw new ArgumentException("Invalid topology size");
        if(points.Any(p=>!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z))||indices.Any(i=>i<0||i>=points.Length))
            throw new ArgumentException("Invalid topology data");
        var parent=Enumerable.Range(0,points.Length).ToArray();var used=new bool[points.Length];
        int Find(int i){while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}return i;}
        void Union(int a,int b){a=Find(a);b=Find(b);if(a!=b)parent[Math.Max(a,b)]=Math.Min(a,b);}
        for(int i=0;i<indices.Length;i+=3){int a=indices[i],b=indices[i+1],c=indices[i+2];used[a]=used[b]=used[c]=true;Union(a,b);Union(a,c);}
        if(weldExact){
            var seen=new Dictionary<Vector3,int>();
            for(int i=0;i<points.Length;i++)if(used[i]){
                if(seen.TryGetValue(points[i],out int other))Union(i,other);else seen.Add(points[i],i);
            }
        }
        var vertices=new SortedDictionary<int,List<int>>();var faces=new Dictionary<int,List<int>>();
        for(int i=0;i<points.Length;i++)if(used[i]){int root=Find(i);if(!vertices.TryGetValue(root,out var v))vertices[root]=v=new();v.Add(i);}
        for(int i=0;i<indices.Length;i+=3){int root=Find(indices[i]);if(!faces.TryGetValue(root,out var f))faces[root]=f=new();f.Add(indices[i]);f.Add(indices[i+1]);f.Add(indices[i+2]);}
        return vertices.Select((kv,id)=>new MeshIsland(id,kv.Value.ToArray(),faces[kv.Key].ToArray())).ToArray();
    }
    public static bool[] Mask(int count,MeshIsland[] islands,IEnumerable<int> selected){
        var result=new bool[count];foreach(int id in selected){
            if(id<0||id>=islands.Length||islands[id].Id!=id)throw new ArgumentException("Invalid island selection");
            foreach(int i in islands[id].Vertices)result[i]=true;
        }
        return result;
    }
}
