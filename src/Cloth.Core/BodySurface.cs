using System.Numerics;
namespace XIVClothPhysics;

// Body skin meshes (e.g. the Bibo+ legs/hips that ship inside the worn model)
// merged into one skinnable source. Pure data; no game access.
public sealed record BodySurfaceSource(Vector3[] Points,int[] Indices,GarmentSkinning.Influence[][] Weights,string[] Palette,string Label){
    public int FaceCount=>Indices.Length/3;
    // 0.5.54: faces that are not real skin (leg/shorts faces found inside the
    // garment model). Same order as the faces; empty when none are tagged.
    public bool[] AuxiliaryFaces {get;init;}=[];
    // 0.5.71: two sources (e.g. a top's own skin and the worn legs' skin).
    public static BodySurfaceSource Combine(BodySurfaceSource a,BodySurfaceSource b){
        var palette=a.Palette.ToList();var map=new int[b.Palette.Length];
        for(int i=0;i<b.Palette.Length;i++){int at=palette.IndexOf(b.Palette[i]);if(at<0){at=palette.Count;palette.Add(b.Palette[i]);}map[i]=at;}
        var weights=a.Weights.Concat(b.Weights.Select(ws=>ws.Select(w=>w.Bone>=0&&w.Bone<map.Length?new GarmentSkinning.Influence(map[w.Bone],w.Weight):w).ToArray())).ToArray();
        int offset=a.Points.Length;
        var aux=a.AuxiliaryFaces.Length==0&&b.AuxiliaryFaces.Length==0?Array.Empty<bool>():
            (a.AuxiliaryFaces.Length>0?a.AuxiliaryFaces:new bool[a.FaceCount]).Concat(b.AuxiliaryFaces.Length>0?b.AuxiliaryFaces:new bool[b.FaceCount]).ToArray();
        return new(a.Points.Concat(b.Points).ToArray(),a.Indices.Concat(b.Indices.Select(i=>i+offset)).ToArray(),weights,palette.ToArray(),a.Label+" + "+b.Label){AuxiliaryFaces=aux};
    }
    public static BodySurfaceSource Merge(IEnumerable<(Vector3[] Points,int[] Indices,GarmentSkinning.Influence[][] Weights,string[] Palette)> parts,string label)=>
        MergeTagged(parts.Select(p=>(p.Points,p.Indices,p.Weights,p.Palette,false)),label);
    public static BodySurfaceSource MergeTagged(IEnumerable<(Vector3[] Points,int[] Indices,GarmentSkinning.Influence[][] Weights,string[] Palette,bool Auxiliary)> parts,string label){
        var points=new List<Vector3>();var indices=new List<int>();var weights=new List<GarmentSkinning.Influence[]>();var aux=new List<bool>();
        var palette=new List<string>();var lookup=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var part in parts){
            if(part.Points.Length!=part.Weights.Length||part.Indices.Length%3!=0||part.Palette.Length<1)throw new ArgumentException("Body mesh skin data mismatch");
            int offset=points.Count;
            var remap=new int[part.Palette.Length];
            for(int k=0;k<remap.Length;k++){
                if(!lookup.TryGetValue(part.Palette[k],out int id)){id=palette.Count;palette.Add(part.Palette[k]);lookup.Add(part.Palette[k],id);}
                remap[k]=id;
            }
            points.AddRange(part.Points);
            foreach(var w in part.Weights){
                if(w.Any(x=>x.Bone<0||x.Bone>=remap.Length))throw new ArgumentException("Body influence outside palette");
                weights.Add(w.Select(x=>new GarmentSkinning.Influence(remap[x.Bone],x.Weight)).ToArray());
            }
            foreach(int i in part.Indices){if(i<0||i>=part.Points.Length)throw new ArgumentException("Body index out of range");indices.Add(i+offset);}
            for(int f=0;f<part.Indices.Length/3;f++)aux.Add(part.Auxiliary);
            if(points.Count>BodySurface.MaxVertices||indices.Count/3>BodySurface.MaxFaces)throw new ArgumentException("Body mesh too large for collision");
        }
        if(indices.Count<3)throw new ArgumentException("No body skin faces");
        return new(points.ToArray(),indices.ToArray(),weights.ToArray(),palette.ToArray(),label){AuxiliaryFaces=aux.Any(x=>x)?aux.ToArray():[]};
    }
    // Lower torso and legs: the region a skirt can touch. Upper body, arms and
    // head are dropped so the collider stays small.
    public static bool IsLowerBodyBone(string name){
        if(name.StartsWith("j_kosi",StringComparison.Ordinal)||name.StartsWith("j_asi",StringComparison.Ordinal)||
           name=="j_sebo_a"||name=="n_hara")return true;
        if(!name.StartsWith("iv_",StringComparison.Ordinal))return false;
        foreach(var upper in new[]{"mune","ude","te_","kubi","kao","sako","kata","hiji","oya","hito","naka","kusu","ko_"})
            if(name.Contains(upper,StringComparison.Ordinal))return false;
        return true;
    }
    public BodySurfaceSource LowerBody(float minimumWeight=.5f){
        var lower=Palette.Select(IsLowerBodyBone).ToArray();
        var keep=Weights.Select(w=>w.Where(x=>lower[x.Bone]).Sum(x=>x.Weight)>=minimumWeight).ToArray();
        var faces=new List<int>();var aux=new List<bool>();
        for(int i=0;i<Indices.Length;i+=3)if(keep[Indices[i]]||keep[Indices[i+1]]||keep[Indices[i+2]]){faces.AddRange(Indices.AsSpan(i,3).ToArray());aux.Add(AuxiliaryFaces.Length>0&&AuxiliaryFaces[i/3]);}
        if(faces.Count<3)throw new ArgumentException("Body skin has no lower-body faces (no j_kosi/j_asi weights)");
        // Compact unused vertices so skinning cost follows the kept region.
        var map=Enumerable.Repeat(-1,Points.Length).ToArray();var pts=new List<Vector3>();var ws=new List<GarmentSkinning.Influence[]>();
        var outIdx=new int[faces.Count];
        for(int i=0;i<faces.Count;i++){
            int v=faces[i];if(map[v]<0){map[v]=pts.Count;pts.Add(Points[v]);ws.Add(Weights[v]);}
            outIdx[i]=map[v];
        }
        return new(pts.ToArray(),outIdx,ws.ToArray(),Palette,Label){AuxiliaryFaces=aux.Any(x=>x)?aux.ToArray():[]};
    }
    public int[] DominantBones()=>Weights.Select(w=>w.Length==0?-1:w.MaxBy(x=>x.Weight).Bone).ToArray();
}

// One-sided collision against a deforming triangle surface. Only a thin band
// outside/inside the skin is resolved; particles deeper than the band are left
// to the capsule core so an open or self-intersecting skin mesh cannot fling
// cloth through the leg. Candidate faces are gathered once per solver step.
public sealed class BodySurface {
    public const int MaxVertices=40000,MaxFaces=60000,Candidates=4;
    public readonly int VertexCount;
    public readonly int[] Indices;
    public int FaceCount=>Indices.Length/3;
    public bool AutoFlipped {get;}
    public bool InvertNormals {get;set;}
    public float OrientationScore {get;}
    public int BoundaryEdges {get;}
    readonly byte[] boundaryFace;   // bit0 ab, bit1 bc, bit2 ca
    readonly bool[] boundaryVertex;
    Vector3[] position;
    readonly Vector3[] vertexNormal;
    readonly bool[] faceActive;
    readonly int[] stamp;int stampId;
    int[] cellStart=[],cellVerts=[];
    readonly int[] vertexFaceStart,vertexFaces;
    readonly bool[] vertexActive;
    readonly float halfMaxEdge;
    readonly List<int> gathered=new(64);
    // Coarse vertex grid (4 cm) for the deep "trapped inside" test.
    int[] coarseStart=[],coarseVerts=[];int cx,cy,cz;const float CoarseCell=.04f;
    public bool UntrapEnabled {get;set;}=true;
    // Per-particle overlap the garment already has with the skin in the bind
    // pose (<=0, PositiveInfinity = clear). When set, only this authored depth
    // is tolerated; a skinned target that sinks into the hips in a bent pose
    // (LBS collapse) no longer licenses the cloth to follow it inside.
    public float[]? RestOverlap {get;set;}
    public static float[] RestOverlapFor(BodySurface rest,IReadOnlyList<Vector3> nodes,float band){
        var result=new float[nodes.Count];
        for(int i=0;i<result.Length;i++)
            result[i]=rest.Query(nodes[i],band+.015f,out _,out float s)&&s<0?Math.Max(s,-band):float.PositiveInfinity;
        return result;
    }
    public int Untrapped {get;private set;}
    Vector3 gridMin;float cellSize=.04f;int nx,ny,nz;
    float searchRadius=.04f;
    int[] candidate=[];byte[] candidateCount=[];
    float[] targetSigned=[];
    public int AuthoredOverlap {get;private set;}
    public int ActiveFaces {get;private set;}
    public int Contacts {get;private set;}
    public int CandidateParticles {get;private set;}
    public float MaxCorrection {get;private set;}
    public bool Ready {get;private set;}
    static long Key(int a,int b)=>a<b?((long)a<<32)|(uint)b:((long)b<<32)|(uint)a;
    public BodySurface(Vector3[] rest,int[] indices,int[]? groups=null){
        if(rest.Length<3||rest.Length>MaxVertices||indices.Length<3||indices.Length%3!=0||indices.Length/3>MaxFaces||
           indices.Any(i=>i<0||i>=rest.Length)||rest.Any(p=>!float.IsFinite(p.LengthSquared())||p.LengthSquared()>10000))
            throw new ArgumentException("Unsupported body surface");
        if(groups!=null&&groups.Length!=rest.Length)throw new ArgumentException("Body group count mismatch");
        var kept=new List<int>(indices.Length);
        for(int i=0;i<indices.Length;i+=3){
            int a=indices[i],b=indices[i+1],c=indices[i+2];
            if(a==b||b==c||a==c)continue;kept.Add(a);kept.Add(b);kept.Add(c);
        }
        if(kept.Count<3)throw new ArgumentException("Body surface has no faces");
        Indices=kept.ToArray();VertexCount=rest.Length;
        // Open edges are judged on position-welded vertices: UV/normal seams and
        // joins between merged skin meshes split indices but are not openings.
        // Quantized to 0.05 mm so float noise in exported seams still welds.
        var weld=new int[rest.Length];var byPosition=new Dictionary<(int,int,int),int>();
        for(int i=0;i<rest.Length;i++){
            var key=((int)MathF.Round(rest[i].X*20000),(int)MathF.Round(rest[i].Y*20000),(int)MathF.Round(rest[i].Z*20000));
            if(!byPosition.TryGetValue(key,out int w)){w=i;byPosition.Add(key,i);}weld[i]=w;
        }
        var edges=new Dictionary<long,int>();
        for(int i=0;i<Indices.Length;i+=3)for(int e=0;e<3;e++){
            int a=weld[Indices[i+e]],b=weld[Indices[i+(e+1)%3]];if(a==b)continue;
            long k=Key(a,b);edges[k]=edges.GetValueOrDefault(k)+1;
        }
        boundaryFace=new byte[FaceCount];boundaryVertex=new bool[VertexCount];int boundary=0;
        foreach(var pair in edges)if(pair.Value==1)boundary++;
        BoundaryEdges=boundary;
        for(int f=0;f<FaceCount;f++)for(int e=0;e<3;e++){
            int a=Indices[3*f+e],b=Indices[3*f+(e+1)%3];
            if(weld[a]!=weld[b]&&edges[Key(weld[a],weld[b])]==1){boundaryFace[f]|=(byte)(1<<e);boundaryVertex[a]=boundaryVertex[b]=true;}
        }
        vertexNormal=new Vector3[VertexCount];faceActive=new bool[FaceCount];stamp=new int[FaceCount];vertexActive=new bool[VertexCount];
        vertexFaceStart=new int[VertexCount+1];
        foreach(int v in Indices)vertexFaceStart[v+1]++;
        for(int i=0;i<VertexCount;i++)vertexFaceStart[i+1]+=vertexFaceStart[i];
        vertexFaces=new int[Indices.Length];var fillFaces=(int[])vertexFaceStart.Clone();
        float maxEdge=0;
        for(int f=0;f<FaceCount;f++)for(int e=0;e<3;e++){
            int v=Indices[3*f+e];vertexFaces[fillFaces[v]++]=f;
            maxEdge=Math.Max(maxEdge,Vector3.Distance(rest[v],rest[Indices[3*f+(e+1)%3]]));
        }
        halfMaxEdge=Math.Min(.08f,maxEdge*.6f);// >= circumradius bound for the point farthest from all vertices
        position=(Vector3[])rest.Clone();
        // Orientation vote: within each dominant-bone group, outward normals
        // point away from the group centroid (a limb segment is roughly a tube).
        AccumulateNormals(rest,false);
        var g=groups??new int[VertexCount];
        var sums=new Dictionary<int,(Vector3 Sum,int Count)>();
        for(int i=0;i<VertexCount;i++){var s=sums.GetValueOrDefault(g[i]);sums[g[i]]=(s.Sum+rest[i],s.Count+1);}
        double score=0;int used=0;
        for(int i=0;i<VertexCount;i++){
            if(vertexNormal[i]==Vector3.Zero)continue;var s=sums[g[i]];if(s.Count<8)continue;
            var radial=rest[i]-s.Sum/s.Count;if(radial.LengthSquared()<1e-8f)continue;
            score+=Math.Sign(Vector3.Dot(vertexNormal[i],radial));used++;
        }
        OrientationScore=used>0?(float)(score/used):0;
        AutoFlipped=OrientationScore<0;
        Update(rest,null,searchRadius);
    }
    bool Flip=>AutoFlipped^InvertNormals;
    void AccumulateNormals(Vector3[] p,bool flip){
        Array.Clear(vertexNormal);ActiveFaces=0;
        for(int f=0;f<FaceCount;f++){
            if(!faceActive[f]&&Ready)continue;
            int a=Indices[3*f],b=Indices[3*f+1],c=Indices[3*f+2];
            var n=Vector3.Cross(p[b]-p[a],p[c]-p[a]);if(flip)n=-n;
            vertexNormal[a]+=n;vertexNormal[b]+=n;vertexNormal[c]+=n;
        }
        for(int i=0;i<VertexCount;i++){float l=vertexNormal[i].Length();vertexNormal[i]=l>1e-12f?vertexNormal[i]/l:Vector3.Zero;}
    }
    public Vector3 Position(int vertex)=>position[vertex];
    // Refit to skinned positions (solver space). valid=false drops faces whose
    // vertices lost every skin influence. Grid rebuilt each call (CSR arrays).
    public void Update(Vector3[] positions,bool[]? valid,float radius){
        if(positions.Length!=VertexCount||valid!=null&&valid.Length!=VertexCount)throw new ArgumentException("Body surface vertex count mismatch");
        if(!float.IsFinite(radius)||radius<.005f||radius>.12f)throw new ArgumentException("Invalid body search radius");
        position=positions;searchRadius=radius;
        Vector3 lo=new(float.MaxValue),hi=new(float.MinValue);
        for(int f=0;f<FaceCount;f++){
            int a=Indices[3*f],b=Indices[3*f+1],c=Indices[3*f+2];
            bool ok=valid==null||valid[a]&&valid[b]&&valid[c];
            var pa=positions[a];var pb=positions[b];var pc=positions[c];
            ok&=float.IsFinite(pa.LengthSquared()+pb.LengthSquared()+pc.LengthSquared())&&Vector3.Cross(pb-pa,pc-pa).LengthSquared()>1e-16f;
            faceActive[f]=ok;
            if(ok){lo=Vector3.Min(lo,Vector3.Min(pa,Vector3.Min(pb,pc)));hi=Vector3.Max(hi,Vector3.Max(pa,Vector3.Max(pb,pc)));}
        }
        Ready=true;AccumulateNormals(positions,Flip);
        ActiveFaces=faceActive.Count(x=>x);
        Array.Clear(vertexActive);
        for(int f=0;f<FaceCount;f++)if(faceActive[f]){vertexActive[Indices[3*f]]=vertexActive[Indices[3*f+1]]=vertexActive[Indices[3*f+2]]=true;}
        if(ActiveFaces==0){nx=ny=nz=0;cellStart=[];cellVerts=[];return;}
        // Vertex grid: each vertex lives in exactly one cell; faces are reached
        // through the one-ring of the nearest vertices.
        cellSize=Math.Max(.01f,radius/3);
        var extent=hi-lo;
        while(true){
            nx=(int)(extent.X/cellSize)+1;ny=(int)(extent.Y/cellSize)+1;nz=(int)(extent.Z/cellSize)+1;
            if((long)nx*ny*nz<=1<<20)break;cellSize*=1.5f;
        }
        gridMin=lo;
        int cells=nx*ny*nz;
        if(cellStart.Length!=cells+1)cellStart=new int[cells+1];else Array.Clear(cellStart);
        for(int v=0;v<VertexCount;v++)if(vertexActive[v]){Cell(positions[v],out int x,out int y,out int z);cellStart[(z*ny+y)*nx+x+1]++;}
        for(int c=0;c<cells;c++)cellStart[c+1]+=cellStart[c];
        if(cellVerts.Length<cellStart[cells])cellVerts=new int[cellStart[cells]];
        var fill=(int[])cellStart.Clone();
        for(int v=0;v<VertexCount;v++)if(vertexActive[v]){Cell(positions[v],out int x,out int y,out int z);cellVerts[fill[(z*ny+y)*nx+x]++]=v;}
        cx=(int)(extent.X/CoarseCell)+1;cy=(int)(extent.Y/CoarseCell)+1;cz=(int)(extent.Z/CoarseCell)+1;
        if((long)cx*cy*cz>1<<20){coarseStart=[];return;}
        int coarse=cx*cy*cz;
        if(coarseStart.Length!=coarse+1)coarseStart=new int[coarse+1];else Array.Clear(coarseStart);
        for(int v=0;v<VertexCount;v++)if(vertexActive[v])coarseStart[CoarseIndex(positions[v])+1]++;
        for(int c=0;c<coarse;c++)coarseStart[c+1]+=coarseStart[c];
        if(coarseVerts.Length<coarseStart[coarse])coarseVerts=new int[coarseStart[coarse]];
        var cfill=(int[])coarseStart.Clone();
        for(int v=0;v<VertexCount;v++)if(vertexActive[v])coarseVerts[cfill[CoarseIndex(positions[v])]++]=v;
    }
    void Cell(Vector3 p,out int x,out int y,out int z){
        x=Math.Clamp((int)((p.X-gridMin.X)/cellSize),0,nx-1);
        y=Math.Clamp((int)((p.Y-gridMin.Y)/cellSize),0,ny-1);
        z=Math.Clamp((int)((p.Z-gridMin.Z)/cellSize),0,nz-1);
    }
    // Ericson, Real-Time Collision Detection 5.1.5. Region: 0 face, 1-3 vertex a/b/c, 4 ab, 5 bc, 6 ca.
    public static Vector3 ClosestPoint(Vector3 p,Vector3 a,Vector3 b,Vector3 c,out Vector3 bary,out int region){
        var ab=b-a;var ac=c-a;var ap=p-a;
        float d1=Vector3.Dot(ab,ap),d2=Vector3.Dot(ac,ap);
        if(d1<=0&&d2<=0){bary=new(1,0,0);region=1;return a;}
        var bp=p-b;float d3=Vector3.Dot(ab,bp),d4=Vector3.Dot(ac,bp);
        if(d3>=0&&d4<=d3){bary=new(0,1,0);region=2;return b;}
        float vc=d1*d4-d3*d2;
        if(vc<=0&&d1>=0&&d3<=0){float t=d1/(d1-d3);bary=new(1-t,t,0);region=4;return a+t*ab;}
        var cp=p-c;float d5=Vector3.Dot(ab,cp),d6=Vector3.Dot(ac,cp);
        if(d6>=0&&d5<=d6){bary=new(0,0,1);region=3;return c;}
        float vb=d5*d2-d1*d6;
        if(vb<=0&&d2>=0&&d6<=0){float t=d2/(d2-d6);bary=new(1-t,0,t);region=6;return a+t*ac;}
        float va=d3*d6-d5*d4;
        if(va<=0&&d4-d3>=0&&d5-d6>=0){float t=(d4-d3)/((d4-d3)+(d5-d6));bary=new(0,1-t,t);region=5;return b+t*(c-b);}
        float denom=1/(va+vb+vc),v=vb*denom,w=vc*denom;
        bary=new(1-v-w,v,w);region=0;return a+ab*v+ac*w;
    }
    bool OnBoundary(int face,int region){
        int a=Indices[3*face],b=Indices[3*face+1],c=Indices[3*face+2];
        return region switch{
            1=>boundaryVertex[a],2=>boundaryVertex[b],3=>boundaryVertex[c],
            4=>(boundaryFace[face]&1)!=0,5=>(boundaryFace[face]&2)!=0,6=>(boundaryFace[face]&4)!=0,_=>false};
    }
    // Signed distance to one face using the interpolated vertex normal.
    public bool Evaluate(Vector3 p,int face,out Vector3 point,out Vector3 normal,out float distance,out float signed){
        int a=Indices[3*face],b=Indices[3*face+1],c=Indices[3*face+2];
        point=ClosestPoint(p,position[a],position[b],position[c],out var bary,out int region);
        distance=Vector3.Distance(p,point);
        normal=vertexNormal[a]*bary.X+vertexNormal[b]*bary.Y+vertexNormal[c]*bary.Z;
        float l=normal.Length();
        if(l<1e-6f){normal=Vector3.Cross(position[b]-position[a],position[c]-position[a]);if(Flip)normal=-normal;l=normal.Length();}
        normal/=l;signed=Vector3.Dot(p-point,normal);
        // An open skin edge (waist cut, ankle) has no inside: never push across it.
        return !(OnBoundary(face,region)&&signed<0);
    }
    // Closest-face query within radius. Used by tests and diagnostics.
    public bool Query(Vector3 p,float radius,out int face,out float signed){
        face=-1;signed=0;float best=radius;
        Gather(p,radius);
        foreach(int f in gathered){
            Evaluate(p,f,out _,out _,out float d,out float s);
            if(d<best){best=d;face=f;signed=s;}
        }
        return face>=0;
    }
    // Faces around the three nearest active skin vertices (one-rings).
    void Gather(Vector3 p,float radius){
        gathered.Clear();if(ActiveFaces==0)return;
        float r=radius+halfMaxEdge,r2=r*r;
        var lo=p-new Vector3(r);var hi=p+new Vector3(r);
        if(hi.X<gridMin.X||hi.Y<gridMin.Y||hi.Z<gridMin.Z||lo.X>gridMin.X+nx*cellSize||lo.Y>gridMin.Y+ny*cellSize||lo.Z>gridMin.Z+nz*cellSize)return;
        int v0=-1,v1=-1,v2=-1;float d0=r2,d1=r2,d2=r2;
        Cell(lo,out int x0,out int y0,out int z0);Cell(hi,out int x1,out int y1,out int z1);
        for(int z=z0;z<=z1;z++)for(int y=y0;y<=y1;y++){
            int row=(z*ny+y)*nx;
            for(int k=cellStart[row+x0];k<cellStart[row+x1+1];k++){
                int v=cellVerts[k];float d=Vector3.DistanceSquared(p,position[v]);
                if(d>=d2)continue;
                if(d<d0){v2=v1;d2=d1;v1=v0;d1=d0;v0=v;d0=d;}
                else if(d<d1){v2=v1;d2=d1;v1=v;d1=d;}
                else{v2=v;d2=d;}
            }
        }
        if(v0<0)return;
        if(++stampId==int.MaxValue){Array.Clear(stamp);stampId=1;}
        void Ring(int v){
            if(v<0)return;
            for(int k=vertexFaceStart[v];k<vertexFaceStart[v+1];k++){int f=vertexFaces[k];if(!faceActive[f]||stamp[f]==stampId)continue;stamp[f]=stampId;gathered.Add(f);}
        }
        Ring(v0);Ring(v1);Ring(v2);
    }
    // Once per solver step: up to four nearest faces within band+margin.
    // targets (optional, same space): the animated skin target of each
    // particle. Where the garment as authored already sits inside the skin
    // (tight waistbands, modelled clipping) that depth is tolerated, so the
    // collider only removes penetration added by the simulation.
    int CoarseIndex(Vector3 p){
        int x=Math.Clamp((int)((p.X-gridMin.X)/CoarseCell),0,cx-1),y=Math.Clamp((int)((p.Y-gridMin.Y)/CoarseCell),0,cy-1),z=Math.Clamp((int)((p.Z-gridMin.Z)/CoarseCell),0,cz-1);
        return (z*cy+y)*cx+x;
    }
    int NearestVertex(Vector3 p,float radius){
        if(coarseStart.Length==0)return -1;
        var lo=p-new Vector3(radius);var hi=p+new Vector3(radius);
        if(hi.X<gridMin.X||hi.Y<gridMin.Y||hi.Z<gridMin.Z||lo.X>gridMin.X+cx*CoarseCell||lo.Y>gridMin.Y+cy*CoarseCell||lo.Z>gridMin.Z+cz*CoarseCell)return -1;
        int x0=Math.Clamp((int)((lo.X-gridMin.X)/CoarseCell),0,cx-1),x1=Math.Clamp((int)((hi.X-gridMin.X)/CoarseCell),0,cx-1);
        int y0=Math.Clamp((int)((lo.Y-gridMin.Y)/CoarseCell),0,cy-1),y1=Math.Clamp((int)((hi.Y-gridMin.Y)/CoarseCell),0,cy-1);
        int z0=Math.Clamp((int)((lo.Z-gridMin.Z)/CoarseCell),0,cz-1),z1=Math.Clamp((int)((hi.Z-gridMin.Z)/CoarseCell),0,cz-1);
        int best=-1;float bestD=radius*radius;
        for(int z=z0;z<=z1;z++)for(int y=y0;y<=y1;y++){
            int row=(z*cy+y)*cx;
            for(int k=coarseStart[row+x0];k<coarseStart[row+x1+1];k++){int v=coarseVerts[k];float d=Vector3.DistanceSquared(p,position[v]);if(d<bestD){bestD=d;best=v;}}
        }
        return best;
    }
    // Cloth that got deeper than the contact band (e.g. into the hips during a
    // pose jump) is invisible to Project and stays inside for good. Such a
    // particle is detected with the nearest skin vertex's normal; if its own
    // animated target is on the outside of that surface, it is walked back
    // toward the target by at most `step` per solver step. Prev moves with it
    // so the recovery adds no velocity. Run after Detect.
    public int Untrap(Vector3[] p,Vector3[] prev,float[] w,Vector3[] targets,float band,float step,float radius=.1f){
        Untrapped=0;
        if(!UntrapEnabled||targets.Length!=p.Length||prev.Length!=p.Length||candidateCount.Length!=p.Length)return 0;
        for(int i=0;i<p.Length;i++){
            if(w[i]==0)continue;
            // Within the band Project already resolves it.
            if(candidateCount[i]>0&&Nearest(p[i],i,out _,out float near,out _)&&near<=band)continue;
            var offset=targets[i]-p[i];float gap=offset.Length();
            if(gap<=band)continue;
            int v=NearestVertex(p[i],radius);if(v<0||vertexNormal[v]==Vector3.Zero||boundaryVertex[v])continue;
            var n=vertexNormal[v];
            if(Vector3.Dot(p[i]-position[v],n)>=-band*.5f)continue;   // not inside
            // Walk toward the animated target when it is outside; if the target
            // itself has sunk into the body (bent pose), push out along the skin normal.
            var move=Vector3.Dot(targets[i]-position[v],n)>=-.005f?offset*(Math.Min(step,gap)/gap):n*step;
            p[i]+=move;prev[i]+=move;Untrapped++;
        }
        return Untrapped;
    }
    public void Detect(Vector3[] p,float[] w,float band,Vector3[]? targets=null){
        if(targets!=null&&targets.Length!=p.Length)throw new ArgumentException("Body target count mismatch");
        if(candidate.Length!=p.Length*Candidates){candidate=new int[p.Length*Candidates];candidateCount=new byte[p.Length];targetSigned=new float[p.Length];}
        Array.Clear(candidateCount);Array.Fill(targetSigned,float.PositiveInfinity);CandidateParticles=0;Contacts=0;MaxCorrection=0;AuthoredOverlap=0;
        float radius=Math.Min(searchRadius,band+.015f);
        Span<float> dist=stackalloc float[Candidates];
        for(int i=0;i<p.Length;i++){
            if(w[i]==0)continue;int n=0;
            Gather(p[i],radius);
            foreach(int f in gathered){
                int a=Indices[3*f],b=Indices[3*f+1],c=Indices[3*f+2];
                float d=Vector3.Distance(p[i],ClosestPoint(p[i],position[a],position[b],position[c],out _,out _));
                if(d>radius)continue;
                int slot;
                if(n<Candidates)slot=n++;
                else{if(d>=dist[Candidates-1])continue;slot=Candidates-1;}
                while(slot>0&&dist[slot-1]>d){dist[slot]=dist[slot-1];candidate[i*Candidates+slot]=candidate[i*Candidates+slot-1];slot--;}
                dist[slot]=d;candidate[i*Candidates+slot]=f;
            }
            candidateCount[i]=(byte)n;if(n>0)CandidateParticles++;
            if(targets!=null&&n>0){
                bool ok=Nearest(targets[i],i,out _,out float d,out float s);
                targetSigned[i]=ok&&d<=band+.015f?s:float.PositiveInfinity;
                if(RestOverlap!=null&&RestOverlap.Length==p.Length)targetSigned[i]=RestOverlap[i];
                if(targetSigned[i]<0)AuthoredOverlap++;
            }
        }
    }
    // Nearest stored candidate face: distance only for all, normal for the winner.
    // Nearest candidate whose contact is allowed; an open-edge rejection falls
    // through to the next-nearest face instead of skipping the particle.
    bool Nearest(Vector3 p,int i,out Vector3 normal,out float distance,out float signed){
        int n=candidateCount[i];
        Span<float> d=stackalloc float[Candidates];Span<int> order=stackalloc int[Candidates];
        for(int k=0;k<n;k++){
            int f=candidate[i*Candidates+k],a=Indices[3*f],b=Indices[3*f+1],c=Indices[3*f+2];
            float dk=Vector3.DistanceSquared(p,ClosestPoint(p,position[a],position[b],position[c],out _,out _));
            int slot=k;while(slot>0&&d[slot-1]>dk){d[slot]=d[slot-1];order[slot]=order[slot-1];slot--;}
            d[slot]=dk;order[slot]=f;
        }
        normal=default;distance=float.PositiveInfinity;signed=0;
        for(int k=0;k<n;k++)if(Evaluate(p,order[k],out _,out normal,out distance,out signed))return true;
        return false;
    }
    // Per iteration. gap: required clearance; band: deepest penetration resolved.
    public int Project(Vector3[] p,float[] w,Vector3[]? contactNormals,float gap,float band,float limit){
        int hits=0;
        for(int i=0;i<p.Length;i++){
            int n=candidateCount.Length==p.Length?candidateCount[i]:0;if(n==0||w[i]==0)continue;
            bool allowed=Nearest(p[i],i,out var bestNormal,out float best,out float bestSigned);
            float need=Math.Min(gap,targetSigned.Length==p.Length?targetSigned[i]:gap);
            if(!allowed||best>band||bestSigned>=need||bestSigned<-band)continue;
            var correction=bestNormal*(need-bestSigned);
            float len=correction.Length();if(len>limit){correction*=limit/len;len=limit;}
            p[i]+=correction;if(contactNormals!=null)contactNormals[i]+=correction;
            MaxCorrection=Math.Max(MaxCorrection,len);hits++;
        }
        Contacts+=hits;return hits;
    }
    // Residual after solving: movable particles still inside the skin band.
    public (int Count,float Depth) Residual(Vector3[] p,float[] w,float band){
        int count=0;float depth=0;
        for(int i=0;i<p.Length;i++){
            if(w[i]==0||candidateCount.Length!=p.Length||candidateCount[i]==0)continue;
            bool allowed=Nearest(p[i],i,out _,out float best,out float bestSigned);
            float authored=Math.Min(0,targetSigned.Length==p.Length?targetSigned[i]:0);
            if(allowed&&best<=band&&bestSigned<authored-1e-4f){count++;depth=Math.Max(depth,authored-bestSigned);}
        }
        return (count,depth);
    }
    // Capsule radius that matches the skin around a capsule segment. Only the
    // middle of the segment is sampled so joints and neighbouring limbs do not
    // inflate it. Returns NaN when fewer than 16 vertices qualify.
    public static float FitRadius(IReadOnlyList<Vector3> vertices,IEnumerable<int> ids,BodyCapsule capsule,float percentile=.5f){
        var axis=capsule.B-capsule.A;float l2=axis.LengthSquared();var d=new List<float>();
        foreach(int i in ids){
            var v=vertices[i];if(!float.IsFinite(v.LengthSquared()))continue;
            float t=l2>1e-10f?Vector3.Dot(v-capsule.A,axis)/l2:0;
            if(l2>1e-10f&&(t<.15f||t>.85f))continue;
            d.Add(Vector3.Distance(v,capsule.A+Math.Clamp(t,0,1)*axis));
        }
        if(d.Count<16)return float.NaN;
        d.Sort();return d[Math.Clamp((int)(percentile*(d.Count-1)),0,d.Count-1)];
    }
}
