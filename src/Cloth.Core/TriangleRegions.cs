using System.Numerics;
namespace XIVClothPhysics;

// Face-level selection; shared-edge adjacency avoids merging surfaces that only touch at a vertex.
public static class TriangleRegions {
    public static int[][] BuildAdjacency(int[] indices) {
        if(indices.Length<3||indices.Length%3!=0||indices.Length>MeshGeometry.MaxIndices)
            throw new ArgumentException("Invalid triangle indices");
        int faces=indices.Length/3;
        var edges=new Dictionary<ulong,List<int>>(indices.Length);
        void Add(int a,int b,int face){
            uint lo=(uint)Math.Min(a,b),hi=(uint)Math.Max(a,b);
            ulong key=((ulong)lo<<32)|hi;
            if(!edges.TryGetValue(key,out var list))edges[key]=list=new();
            list.Add(face);
        }
        for(int f=0;f<faces;f++){
            int k=f*3,a=indices[k],b=indices[k+1],c=indices[k+2];
            if(a<0||b<0||c<0)throw new ArgumentException("Negative vertex index");
            Add(a,b,f);Add(b,c,f);Add(c,a,f);
        }
        var neighbors=Enumerable.Range(0,faces).Select(_=>new HashSet<int>()).ToArray();
        foreach(var list in edges.Values){
            if(list.Count<2)continue;
            int first=list[0];
            for(int i=1;i<list.Count;i++){int other=list[i];if(other==first)continue;neighbors[first].Add(other);neighbors[other].Add(first);}
        }
        return neighbors.Select(x=>x.Order().ToArray()).ToArray();
    }
    public static Vector3[] FaceNormals(Vector3[] points,int[] indices){
        if(indices.Length%3!=0||indices.Any(i=>i<0||i>=points.Length))throw new ArgumentException("Invalid topology");
        var normals=new Vector3[indices.Length/3];
        for(int f=0;f<normals.Length;f++){
            int k=f*3;var n=Vector3.Cross(points[indices[k+1]]-points[indices[k]],points[indices[k+2]]-points[indices[k]]);
            normals[f]=n.LengthSquared()>1e-12f?Vector3.Normalize(n):Vector3.Zero;
        }
        return normals;
    }
    // Expands exactly one edge-adjacent ring; user can inspect between expansions.
    public static bool[] GrowOneRing(bool[] selected,int[][] neighbors,Vector3[] normals,float maxAngleDegrees){
        if(selected.Length!=neighbors.Length||selected.Length!=normals.Length||!float.IsFinite(maxAngleDegrees)||maxAngleDegrees<0||maxAngleDegrees>90)
            throw new ArgumentException("Invalid region expansion request");
        var result=(bool[])selected.Clone();float threshold=MathF.Cos(maxAngleDegrees*MathF.PI/180f);
        for(int f=0;f<selected.Length;f++)if(selected[f]){
            foreach(int n in neighbors[f]){
                if(n<0||n>=selected.Length)throw new ArgumentException("Invalid adjacency");
                if(normals[f].LengthSquared()<.5f||normals[n].LengthSquared()<.5f)continue;
                if(MathF.Abs(Vector3.Dot(normals[f],normals[n]))>=threshold)result[n]=true;
            }
        }
        return result;
    }
    // A boundary vertex used by any unselected face stays fixed.
    public static bool[] BuildInteriorVertexMask(int vertexCount,int[] indices,bool[] selectedFaces){
        if(vertexCount<1||vertexCount>MeshGeometry.MaxVertices||indices.Length<3||indices.Length%3!=0||
           selectedFaces.Length!=indices.Length/3||indices.Any(i=>i<0||i>=vertexCount))
            throw new ArgumentException("Invalid face mask");
        var selected=new bool[vertexCount];var protectedVertex=new bool[vertexCount];
        for(int f=0;f<selectedFaces.Length;f++)for(int j=0;j<3;j++){
            int v=indices[f*3+j];if(selectedFaces[f])selected[v]=true;else protectedVertex[v]=true;
        }
        for(int i=0;i<vertexCount;i++)selected[i]&=!protectedVertex[i];
        return selected;
    }
    // Screen-space hit test; larger depth is nearer the camera.
    public static int HitTest(Vector2[] screen,float[] depth,int[] indices,Vector2 cursor){
        if(screen.Length!=depth.Length||indices.Length%3!=0||indices.Any(i=>i<0||i>=screen.Length))throw new ArgumentException("Invalid hit-test data");
        int hit=-1;float best=float.NegativeInfinity;
        for(int f=0;f<indices.Length/3;f++){
            int k=f*3,a=indices[k],b=indices[k+1],c=indices[k+2];
            var v0=screen[b]-screen[a];var v1=screen[c]-screen[a];var v2=cursor-screen[a];
            float d00=Vector2.Dot(v0,v0),d01=Vector2.Dot(v0,v1),d11=Vector2.Dot(v1,v1);
            float d20=Vector2.Dot(v2,v0),d21=Vector2.Dot(v2,v1),den=d00*d11-d01*d01;
            if(MathF.Abs(den)<1e-5f)continue;
            float v=(d11*d20-d01*d21)/den,w=(d00*d21-d01*d20)/den,u=1-v-w;
            if(u<-.001f||v<-.001f||w<-.001f)continue;
            float z=(depth[a]+depth[b]+depth[c])/3f;
            if(z>best){best=z;hit=f;}
        }
        return hit;
    }
}
