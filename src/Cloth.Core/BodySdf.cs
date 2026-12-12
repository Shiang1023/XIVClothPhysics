using System.Numerics;
namespace XIVClothPhysics;

// 0.5.62: solid skin. The body skin is split by dominant bone into segments
// (hips, thighs, calves, ...). Each segment gets a signed distance grid in the
// bind pose (negative inside), so any depth inside the skin knows how far and
// which way the nearest skin is - no thin band, no capsule core, no gap
// between them. Each frame every segment follows its own skin vertices with a
// best-fit rotation, uniform scale and translation.
// Open cut edges (where a segment meets the next one, waist top, ankles) count
// as outside, so a segment never grows a phantom solid past its cut.
public sealed class BodySdf {
    public sealed class Segment {
        public int Bone,Faces,Nx,Ny,Nz;public float Cell;public Vector3 Min;
        public float[] Dist=[];public int[] Vertices=[];
        public Vector3 RestCentroid;public float RestSpread;
        public Quaternion R=Quaternion.Identity;public float S=1;public Vector3 T;public bool Valid,Fitted;public float FitError;
        public Quaternion Rp=Quaternion.Identity;public float Sp=1;public Vector3 Tp;public bool HasPrevious;
        public Vector3 WorldMin,WorldMax;   // 0.5.69: box of the grid in the current pose
    }
    public readonly Segment[] Segments;
    readonly Vector3[] rest;
    public int Contacts {get;private set;}
    public float MaxCorrection {get;private set;}
    public int Cells=>Segments.Sum(s=>s.Dist.Length);
    public int VertexCount=>rest.Length;
    BodySdf(Vector3[] rest,Segment[] segments){this.rest=rest;Segments=segments;}
    // 0.5.67: same grids, own pose (e.g. the latest body pose next to the
    // delayed one the solver uses).
    public BodySdf Twin()=>new(rest,Segments.Select(s=>new Segment{Bone=s.Bone,Faces=s.Faces,Nx=s.Nx,Ny=s.Ny,Nz=s.Nz,Cell=s.Cell,Min=s.Min,Dist=s.Dist,Vertices=s.Vertices,RestCentroid=s.RestCentroid,RestSpread=s.RestSpread}).ToArray());

    // region: 0 face, 1 ab, 2 bc, 3 ca, 4 a, 5 b, 6 c (Ericson).
    public static Vector3 Closest(Vector3 p,Vector3 a,Vector3 b,Vector3 c,out int region){
        var ab=b-a;var ac=c-a;var ap=p-a;
        float d1=Vector3.Dot(ab,ap),d2=Vector3.Dot(ac,ap);
        if(d1<=0&&d2<=0){region=4;return a;}
        var bp=p-b;float d3=Vector3.Dot(ab,bp),d4=Vector3.Dot(ac,bp);
        if(d3>=0&&d4<=d3){region=5;return b;}
        float vc=d1*d4-d3*d2;
        if(vc<=0&&d1>=0&&d3<=0){region=1;return a+ab*(d1/(d1-d3));}
        var cp=p-c;float d5=Vector3.Dot(ab,cp),d6=Vector3.Dot(ac,cp);
        if(d6>=0&&d5<=d6){region=6;return c;}
        float vb=d5*d2-d1*d6;
        if(vb<=0&&d2>=0&&d6<=0){region=3;return a+ac*(d2/(d2-d6));}
        float va=d3*d6-d5*d4;
        if(va<=0&&d4-d3>=0&&d5-d6>=0){region=2;return b+(c-b)*((d4-d3)/((d4-d3)+(d5-d6)));}
        float den=1/(va+vb+vc);region=0;return a+ab*(vb*den)+ac*(vc*den);
    }
    static long EdgeKey(int a,int b)=>a<b?((long)a<<32)|(uint)b:((long)b<<32)|(uint)a;

    // faceMask: false = not skin (e.g. shorts inside the garment model).
    public static BodySdf Build(Vector3[] rest,int[] indices,int[] dominant,bool[]? faceMask=null,bool invert=false,float cell=.01f,float margin=.05f,int minFaces=30,int maxCellsPerSegment=90000){
        if(dominant.Length!=rest.Length||indices.Length%3!=0)throw new ArgumentException("SDF input mismatch");
        // Position-welded vertex ids, so UV seams are not taken for cut edges.
        var weldMap=new Dictionary<(int,int,int),int>();var weld=new int[rest.Length];
        for(int i=0;i<rest.Length;i++){
            var key=((int)MathF.Round(rest[i].X*10000),(int)MathF.Round(rest[i].Y*10000),(int)MathF.Round(rest[i].Z*10000));
            if(!weldMap.TryGetValue(key,out int id)){id=weldMap.Count;weldMap[key]=id;}
            weld[i]=id;
        }
        var groups=new Dictionary<int,List<int>>();
        for(int f=0;f<indices.Length/3;f++){
            if(faceMask!=null&&f<faceMask.Length&&!faceMask[f])continue;
            int a=indices[3*f],b=indices[3*f+1],c=indices[3*f+2];
            if(weld[a]==weld[b]||weld[b]==weld[c]||weld[a]==weld[c])continue;
            int da=dominant[a],db=dominant[b],dc=dominant[c];
            int bone=db==dc?db:da;
            if(bone<0)continue;
            if(!groups.TryGetValue(bone,out var list))groups[bone]=list=[];
            list.Add(f);
        }
        var chosen=groups.Where(g=>g.Value.Count>=minFaces).OrderBy(g=>g.Key).ToList();
        // One winding decision for the whole body: outward normals point away
        // from the segment centre for the majority of faces.
        double vote=0;
        foreach(var (bone,faces) in chosen){
            var centre=Vector3.Zero;int n=0;
            foreach(int f in faces)for(int k=0;k<3;k++){centre+=rest[indices[3*f+k]];n++;}
            centre/=n;
            foreach(int f in faces){
                var a=rest[indices[3*f]];var nrm=Vector3.Cross(rest[indices[3*f+1]]-a,rest[indices[3*f+2]]-a);
                var fc=(a+rest[indices[3*f+1]]+rest[indices[3*f+2]])/3;
                vote+=Math.Sign(Vector3.Dot(nrm,fc-centre));
            }
        }
        bool flip=(vote<0)^invert;
        var segments=new List<Segment>();
        foreach(var (bone,faces) in chosen)segments.Add(BuildSegment(rest,indices,weld,bone,faces,flip,cell,margin,maxCellsPerSegment));
        if(segments.Count==0)throw new ArgumentException("No skin segment has enough faces");
        return new(rest,segments.ToArray());
    }
    static Segment BuildSegment(Vector3[] rest,int[] indices,int[] weld,int bone,List<int> faces,bool flip,float cell,float margin,int maxCells){
        var seg=new Segment{Bone=bone,Faces=faces.Count};
        var verts=new HashSet<int>();foreach(int f in faces)for(int k=0;k<3;k++)verts.Add(indices[3*f+k]);
        seg.Vertices=verts.ToArray();
        var min=new Vector3(float.MaxValue);var max=new Vector3(float.MinValue);
        foreach(int v in seg.Vertices){min=Vector3.Min(min,rest[v]);max=Vector3.Max(max,rest[v]);}
        min-=new Vector3(margin);max+=new Vector3(margin);
        var size=max-min;
        float volume=size.X*size.Y*size.Z;
        if(volume/(cell*cell*cell)>maxCells)cell=MathF.Cbrt(volume/maxCells);
        seg.Cell=cell;seg.Min=min;
        seg.Nx=(int)MathF.Ceiling(size.X/cell)+1;seg.Ny=(int)MathF.Ceiling(size.Y/cell)+1;seg.Nz=(int)MathF.Ceiling(size.Z/cell)+1;
        int total=seg.Nx*seg.Ny*seg.Nz;
        // Rest fit frame.
        var centroid=Vector3.Zero;foreach(int v in seg.Vertices)centroid+=rest[v];centroid/=seg.Vertices.Length;
        float spread=0;foreach(int v in seg.Vertices)spread+=Vector3.DistanceSquared(rest[v],centroid);
        seg.RestCentroid=centroid;seg.RestSpread=spread;
        // Topology inside this segment: cut edges, face/edge/vertex normals.
        var faceNormal=new Vector3[faces.Count];
        var edgeFaces=new Dictionary<long,List<int>>();var vertexNormal=new Dictionary<int,Vector3>();
        for(int t=0;t<faces.Count;t++){
            int f=faces[t];int a=indices[3*f],b=indices[3*f+1],c=indices[3*f+2];
            var n=Vector3.Cross(rest[b]-rest[a],rest[c]-rest[a]);float len=n.Length();
            n=len>1e-12f?n/len:Vector3.Zero;if(flip)n=-n;faceNormal[t]=n;
            foreach(var (x,y) in new[]{(a,b),(b,c),(c,a)}){
                long key=EdgeKey(weld[x],weld[y]);
                if(!edgeFaces.TryGetValue(key,out var l))edgeFaces[key]=l=[];
                l.Add(t);
            }
            foreach(int x in new[]{a,b,c})vertexNormal[weld[x]]=vertexNormal.GetValueOrDefault(weld[x])+n;
        }
        var boundaryVertex=new HashSet<int>();
        foreach(var (key,l) in edgeFaces)if(l.Count==1){boundaryVertex.Add((int)(key>>32));boundaryVertex.Add((int)(key&0xffffffff));}
        var cd=new float[total];Array.Fill(cd,float.PositiveInfinity);var ct=new int[total];Array.Fill(ct,-1);
        int Index(int i,int j,int k)=>(k*seg.Ny+j)*seg.Nx+i;
        Vector3 Centre(int i,int j,int k)=>min+new Vector3(i,j,k)*cell;
        // Narrow band: exact distance to every face near it.
        for(int t=0;t<faces.Count;t++){
            int f=faces[t];var a=rest[indices[3*f]];var b=rest[indices[3*f+1]];var c=rest[indices[3*f+2]];
            var lo=Vector3.Min(a,Vector3.Min(b,c))-new Vector3(2*cell);var hi=Vector3.Max(a,Vector3.Max(b,c))+new Vector3(2*cell);
            int i0=Math.Max(0,(int)MathF.Floor((lo.X-min.X)/cell)),i1=Math.Min(seg.Nx-1,(int)MathF.Ceiling((hi.X-min.X)/cell));
            int j0=Math.Max(0,(int)MathF.Floor((lo.Y-min.Y)/cell)),j1=Math.Min(seg.Ny-1,(int)MathF.Ceiling((hi.Y-min.Y)/cell));
            int k0=Math.Max(0,(int)MathF.Floor((lo.Z-min.Z)/cell)),k1=Math.Min(seg.Nz-1,(int)MathF.Ceiling((hi.Z-min.Z)/cell));
            for(int k=k0;k<=k1;k++)for(int j=j0;j<=j1;j++)for(int i=i0;i<=i1;i++){
                var p=Centre(i,j,k);float d=Vector3.Distance(p,Closest(p,a,b,c,out _));
                int id=Index(i,j,k);if(d<cd[id]){cd[id]=d;ct[id]=t;}
            }
        }
        // Propagate the closest face outward/inward (fast sweeping, 8 orders x 2).
        for(int round=0;round<2;round++)for(int order=0;order<8;order++){
            int di=(order&1)==0?1:-1,dj=(order&2)==0?1:-1,dk=(order&4)==0?1:-1;
            for(int kk=0;kk<seg.Nz;kk++){int k=dk>0?kk:seg.Nz-1-kk;
            for(int jj=0;jj<seg.Ny;jj++){int j=dj>0?jj:seg.Ny-1-jj;
            for(int ii=0;ii<seg.Nx;ii++){int i=di>0?ii:seg.Nx-1-ii;
                int id=Index(i,j,k);var p=Centre(i,j,k);
                void Try(int ni,int nj,int nk){
                    if(ni<0||nj<0||nk<0||ni>=seg.Nx||nj>=seg.Ny||nk>=seg.Nz)return;
                    int t=ct[Index(ni,nj,nk)];if(t<0||t==ct[id])return;
                    int f=faces[t];
                    float d=Vector3.Distance(p,Closest(p,rest[indices[3*f]],rest[indices[3*f+1]],rest[indices[3*f+2]],out _));
                    if(d<cd[id]){cd[id]=d;ct[id]=t;}
                }
                Try(i-di,j,k);Try(i,j-dj,k);Try(i,j,k-dk);
            }}}
        }
        // Sign from the closest feature; a cut edge or its vertex means outside.
        seg.Dist=new float[total];
        for(int k=0;k<seg.Nz;k++)for(int j=0;j<seg.Ny;j++)for(int i=0;i<seg.Nx;i++){
            int id=Index(i,j,k);int t=ct[id];
            if(t<0){seg.Dist[id]=1;continue;}
            int f=faces[t];int a=indices[3*f],b=indices[3*f+1],c=indices[3*f+2];
            var p=Centre(i,j,k);var q=Closest(p,rest[a],rest[b],rest[c],out int region);
            Vector3 n;bool cut=false;
            switch(region){
                case 0:n=faceNormal[t];break;
                case 1:case 2:case 3:{
                    var (x,y)=region==1?(a,b):region==2?(b,c):(c,a);
                    var l=edgeFaces[EdgeKey(weld[x],weld[y])];
                    if(l.Count<2)cut=true;n=Vector3.Zero;foreach(int s in l)n+=faceNormal[s];break;}
                default:{
                    int x=region==4?a:region==5?b:c;
                    if(boundaryVertex.Contains(weld[x]))cut=true;n=vertexNormal[weld[x]];break;}
            }
            float d=cd[id];
            seg.Dist[id]=cut||Vector3.Dot(p-q,n)>=0?d:-d;
        }
        return seg;
    }
    float Sample(Segment s,Vector3 x,out bool inside){
        var g=(x-s.Min)/s.Cell;
        inside=g.X>=0&&g.Y>=0&&g.Z>=0&&g.X<=s.Nx-1&&g.Y<=s.Ny-1&&g.Z<=s.Nz-1;
        if(!inside)return float.PositiveInfinity;
        int i=Math.Min((int)g.X,s.Nx-2),j=Math.Min((int)g.Y,s.Ny-2),k=Math.Min((int)g.Z,s.Nz-2);
        float fx=g.X-i,fy=g.Y-j,fz=g.Z-k;
        float V(int a,int b,int c)=>s.Dist[((k+c)*s.Ny+(j+b))*s.Nx+(i+a)];
        float x00=V(0,0,0)+(V(1,0,0)-V(0,0,0))*fx,x10=V(0,1,0)+(V(1,1,0)-V(0,1,0))*fx;
        float x01=V(0,0,1)+(V(1,0,1)-V(0,0,1))*fx,x11=V(0,1,1)+(V(1,1,1)-V(0,1,1))*fx;
        float y0=x00+(x10-x00)*fy,y1=x01+(x11-x01)*fy;
        return y0+(y1-y0)*fz;
    }
    Vector3 Gradient(Segment s,Vector3 x){
        float h=s.Cell*.5f;
        var g=new Vector3(Sample(s,x+new Vector3(h,0,0),out _)-Sample(s,x-new Vector3(h,0,0),out _),
            Sample(s,x+new Vector3(0,h,0),out _)-Sample(s,x-new Vector3(0,h,0),out _),
            Sample(s,x+new Vector3(0,0,h),out _)-Sample(s,x-new Vector3(0,0,h),out _));
        if(!float.IsFinite(g.LengthSquared())||g.LengthSquared()<1e-12f)return Vector3.Zero;
        return Vector3.Normalize(g);
    }
    // Bind pose query (authored overlap of the garment's rest shape).
    public float QueryRest(Vector3 x){
        float best=float.PositiveInfinity;
        foreach(var s in Segments){float d=Sample(s,x,out bool inside);if(inside&&d<best)best=d;}
        return best;
    }
    // Follow the skin: best similarity fit of each segment's rest vertices to
    // their current positions (Horn's quaternion method, warm-started).
    public void Update(Vector3[] current,bool[]? valid){
        if(current.Length!=rest.Length)throw new ArgumentException("SDF skin count mismatch");
        foreach(var s in Segments){
            var cx=Vector3.Zero;var cy=Vector3.Zero;int n=0;
            foreach(int v in s.Vertices)if(valid==null||valid[v]){cx+=rest[v];cy+=current[v];n++;}
            if(n<8){s.Valid=false;continue;}
            cx/=n;cy/=n;
            float sxx=0,sxy=0,sxz=0,syx=0,syy=0,syz=0,szx=0,szy=0,szz=0,spread=0;
            foreach(int v in s.Vertices){
                if(valid!=null&&!valid[v])continue;
                var a=rest[v]-cx;var b=current[v]-cy;spread+=a.LengthSquared();
                sxx+=a.X*b.X;sxy+=a.X*b.Y;sxz+=a.X*b.Z;syx+=a.Y*b.X;syy+=a.Y*b.Y;syz+=a.Y*b.Z;szx+=a.Z*b.X;szy+=a.Z*b.Y;szz+=a.Z*b.Z;
            }
            // Horn's symmetric 4x4 (w,x,y,z); largest eigenvector = rotation.
            var N=new float[4,4]{
                {sxx+syy+szz,syz-szy,szx-sxz,sxy-syx},
                {syz-szy,sxx-syy-szz,sxy+syx,szx+sxz},
                {szx-sxz,sxy+syx,-sxx+syy-szz,syz+szy},
                {sxy-syx,szx+sxz,syz+szy,-sxx-syy+szz}};
            // Shift by a Gershgorin bound so the top eigenvalue dominates.
            float shift=0;
            for(int r=0;r<4;r++){float off=0;for(int c=0;c<4;c++)if(c!=r)off+=MathF.Abs(N[r,c]);shift=Math.Max(shift,off-N[r,r]);}
            shift+=1e-6f;
            var q=new Vector4(s.R.W,s.R.X,s.R.Y,s.R.Z);if(q.LengthSquared()<.5f)q=new(1,0,0,0);
            for(int it=0;it<(s.Fitted?40:400);it++){
                var next=new Vector4(
                    N[0,0]*q.X+N[0,1]*q.Y+N[0,2]*q.Z+N[0,3]*q.W+shift*q.X,
                    N[1,0]*q.X+N[1,1]*q.Y+N[1,2]*q.Z+N[1,3]*q.W+shift*q.Y,
                    N[2,0]*q.X+N[2,1]*q.Y+N[2,2]*q.Z+N[2,3]*q.W+shift*q.Z,
                    N[3,0]*q.X+N[3,1]*q.Y+N[3,2]*q.Z+N[3,3]*q.W+shift*q.W);
                float l=next.Length();if(!(l>1e-20f))break;q=next/l;
            }
            var R=Quaternion.Normalize(new Quaternion(q.Y,q.Z,q.W,q.X));
            float dot=0;
            foreach(int v in s.Vertices){if(valid!=null&&!valid[v])continue;dot+=Vector3.Dot(current[v]-cy,Vector3.Transform(rest[v]-cx,R));}
            float S=spread>1e-12f?Math.Clamp(dot/spread,.7f,1.4f):1;
            s.HasPrevious=s.Fitted;s.Rp=s.R;s.Sp=s.S;s.Tp=s.T;
            s.R=R;s.S=S;s.T=cy-S*Vector3.Transform(cx,R);s.Valid=float.IsFinite(s.T.LengthSquared());s.Fitted=s.Valid;
            float err=0;
            foreach(int v in s.Vertices){if(valid!=null&&!valid[v])continue;err+=Vector3.DistanceSquared(current[v],S*Vector3.Transform(rest[v],R)+s.T);}
            s.FitError=MathF.Sqrt(err/n);
            var size=new Vector3(s.Nx-1,s.Ny-1,s.Nz-1)*s.Cell;var lo=new Vector3(float.MaxValue);var hi=new Vector3(float.MinValue);
            for(int c=0;c<8;c++){
                var corner=s.Min+new Vector3((c&1)!=0?size.X:0,(c&2)!=0?size.Y:0,(c&4)!=0?size.Z:0);
                var w=S*Vector3.Transform(corner,R)+s.T;lo=Vector3.Min(lo,w);hi=Vector3.Max(hi,w);
            }
            s.WorldMin=lo;s.WorldMax=hi;
        }
    }
    // Union of all segments: the smallest signed distance wins.
    public bool Query(Vector3 p,out float signed,out Vector3 normal)=>Query(p,out signed,out normal,out _);
    bool Query(Vector3 p,out float signed,out Vector3 normal,out int segment){
        signed=float.PositiveInfinity;normal=Vector3.Zero;Segment? best=null;Vector3 bestX=default;segment=-1;
        for(int si=0;si<Segments.Length;si++){var s=Segments[si];
            if(!s.Valid)continue;
            // 0.5.69: cheap box test before the rotation (most samples touch 1-2 segments).
            if(p.X<s.WorldMin.X||p.Y<s.WorldMin.Y||p.Z<s.WorldMin.Z||p.X>s.WorldMax.X||p.Y>s.WorldMax.Y||p.Z>s.WorldMax.Z)continue;
            var x=Vector3.Transform(p-s.T,Quaternion.Conjugate(s.R))/s.S;
            float d=Sample(s,x,out bool inside);
            if(!inside)continue;d*=s.S;
            if(d<signed){signed=d;best=s;bestX=x;segment=si;}
        }
        if(best==null)return false;
        var g=Gradient(best,bestX);
        // Exactly on a medial point the gradient vanishes; any way out will do.
        if(g==Vector3.Zero)g=Gradient(best,bestX+new Vector3(best.Cell*.37f,best.Cell*.11f,best.Cell*.23f));
        if(g==Vector3.Zero)g=Vector3.UnitX;
        normal=Vector3.Transform(g,best.R);return true;
    }
    // 0.5.63: which segment each particle touched this step (for friction).
    int[] touch=[];Vector3[] touchNormal=[];
    public int Stuck {get;private set;}
    // 0.5.64: side memory inside the solid skin. A fast move can carry cloth
    // past a thigh's middle within one step; the nearest skin is then on the
    // far side and the plain push finished the crossing before any end-of-step
    // check could see it. Each particle keeps, in the segment's own frame, the
    // outward direction it had while it was last outside; if a push would send
    // it out the opposite way, it is pushed back along the remembered side.
    int[] memorySegment=[];Vector3[] memoryNormal=[];float[] startDepth=[];
    public int SideRescues {get;private set;}
    public bool KeepSides {get;set;}=true;
    public void BeginStep(Vector3[] p,float[] w){
        int count=p.Length;
        if(touch.Length!=count){touch=new int[count];touchNormal=new Vector3[count];memorySegment=new int[count];memoryNormal=new Vector3[count];startDepth=new float[count];Array.Fill(memorySegment,-1);}
        Array.Fill(touch,-1);SideRescues=0;Array.Fill(startDepth,float.PositiveInfinity);
        for(int i=0;i<count;i++){
            if(w[i]==0||!Query(p[i],out float d,out var n,out int seg))continue;
            startDepth[i]=d;
            if(!KeepSides)continue;
            if(d<-.005f)continue;   // already inside: keep the side it had before
            var s=Segments[seg];
            memorySegment[i]=seg;memoryNormal[i]=Vector3.Transform(n,Quaternion.Conjugate(s.R));
        }
    }
    public void BeginStep(int count)=>BeginStep(new Vector3[count],new float[count]);
    public int Project(Vector3[] p,float[] w,Vector3[]? contactNormals,float gap,float limit,float[]? tolerance){
        Contacts=0;MaxCorrection=0;
        for(int i=0;i<p.Length;i++){
            if(w[i]==0||!Query(p[i],out float d,out var n,out int seg))continue;
            float need=Math.Min(gap,tolerance!=null&&i<tolerance.Length?tolerance[i]:gap);
            if(d>=need){if(touch.Length==p.Length&&d<need+.004f){touch[i]=seg;touchNormal[i]=n;}continue;}
            if(KeepSides&&memorySegment.Length==p.Length&&memorySegment[i]==seg){
                var remembered=Vector3.Transform(memoryNormal[i],Segments[seg].R);
                if(Vector3.Dot(n,remembered)<0){n=remembered;d=Math.Min(d,-Math.Abs(d));SideRescues++;}
            }
            if(touch.Length==p.Length&&d<need+.004f){touch[i]=seg;touchNormal[i]=n;}
            float move=Math.Min(need-d,limit);var correction=n*move;
            p[i]+=correction;if(contactNormals!=null)contactNormals[i]+=correction;
            Contacts++;MaxCorrection=Math.Max(MaxCorrection,move);
        }
        return Contacts;
    }
    // 0.5.65: faces, not only vertices. A coarse skirt (300 vertices) can have
    // every vertex outside a thigh while the thigh pokes through the middle of a
    // big triangle. Face centres and edge midpoints near the skin are pushed out
    // too, moving the face's vertices, with the same per-face side memory.
    int[] faceCandidates=[];int faceCandidateCount;int[] faceMemorySegment=[];Vector3[] faceMemoryNormal=[];
    public int FaceContacts {get;private set;}
    public float CurveRadius {get;set;}=.06f;
    public float MaxSag {get;set;}=.03f;
    public int FaceRescues {get;private set;}
    public void BeginFaces(Vector3[] p,float[] w,(int A,int B,int C)[] faces,float reach=.06f){
        if(faceMemorySegment.Length!=faces.Length){faceMemorySegment=new int[faces.Length];faceMemoryNormal=new Vector3[faces.Length];faceCandidates=new int[faces.Length];Array.Fill(faceMemorySegment,-1);}
        faceCandidateCount=0;FaceContacts=0;FaceRescues=0;
        for(int f=0;f<faces.Length;f++){
            var (a,b,c)=faces[f];
            if(w[a]==0&&w[b]==0&&w[c]==0)continue;
            if(!Query((p[a]+p[b]+p[c])/3,out float d,out var n,out int seg)||d>reach)continue;
            faceCandidates[faceCandidateCount++]=f;
            if(KeepSides&&d>=-.005f){faceMemorySegment[f]=seg;faceMemoryNormal[f]=Vector3.Transform(n,Quaternion.Conjugate(Segments[seg].R));}
        }
    }
    public int ProjectFaces(Vector3[] p,float[] w,(int A,int B,int C)[] faces,Vector3[]? contactNormals,float gap,float limit,float[]? tolerance){
        int hits=0;Span<int> verts=stackalloc int[3];
        for(int k=0;k<faceCandidateCount;k++){
            int f=faceCandidates[k];var (a,b,c)=faces[f];
            for(int sample=0;sample<4;sample++){
                int count;Vector3 at;float span;
                switch(sample){
                    case 0:at=(p[a]+p[b]+p[c])/3;verts[0]=a;verts[1]=b;verts[2]=c;count=3;
                        span=MathF.Sqrt(Math.Max(Vector3.DistanceSquared(p[a],p[b]),Math.Max(Vector3.DistanceSquared(p[b],p[c]),Vector3.DistanceSquared(p[c],p[a]))));break;
                    case 1:at=(p[a]+p[b])*.5f;verts[0]=a;verts[1]=b;count=2;span=Vector3.Distance(p[a],p[b]);break;
                    case 2:at=(p[b]+p[c])*.5f;verts[0]=b;verts[1]=c;count=2;span=Vector3.Distance(p[b],p[c]);break;
                    default:at=(p[c]+p[a])*.5f;verts[0]=c;verts[1]=a;count=2;span=Vector3.Distance(p[c],p[a]);break;
                }
                if(!Query(at,out float d,out var n,out int seg))continue;
                // 0.5.66: a straight edge between two points resting on a round
                // leg dips into it by the sagitta L^2/(8R). That is normal for a
                // coarse mesh; pushing it out lifted every hugging face and the
                // whole skirt crept up to the waist. Only deeper than that counts.
                float sag=Math.Min(span*span/(8*CurveRadius),MaxSag);
                // Only while the face's corners rest on the skin; corners well
                // outside with the middle inside is a real pierce.
                if(sag>1e-5f&&startDepth.Length==p.Length){
                    float rest=0;for(int i=0;i<count;i++){float v=startDepth[verts[i]];rest+=float.IsFinite(v)?Math.Max(v,0):2*sag;}   // off the grid = far outside
                    rest/=count;sag*=Math.Clamp(2-rest/sag,0,1);   // full while resting, none once a sag's depth clear
                }
                float need=gap;
                if(tolerance!=null)for(int i=0;i<count;i++)if(verts[i]<tolerance.Length)need=Math.Min(need,tolerance[verts[i]]);
                need-=sag;
                if(d>=need)continue;
                if(KeepSides&&faceMemorySegment[f]==seg){
                    var remembered=Vector3.Transform(faceMemoryNormal[f],Segments[seg].R);
                    if(Vector3.Dot(n,remembered)<0){n=remembered;d=-Math.Abs(d);FaceRescues++;}
                }
                float move=Math.Min(need-d,limit);var correction=n*move;bool any=false;
                for(int i=0;i<count;i++){int v=verts[i];if(w[v]==0)continue;p[v]+=correction;if(contactNormals!=null)contactNormals[v]+=correction;any=true;}
                if(any)hits++;
            }
        }
        FaceContacts+=hits;return hits;
    }
    // Cloth touching the skin moves with the skin under it instead of sliding
    // off: the tangential part of its motion relative to that skin is reduced
    // by mu (1 = sticks). Relative to the skin segment, not the character root,
    // so a rising thigh carries the hem on top of it.
    public int Friction(Vector3[] p,Vector3[] prev,float[] w,float mu){
        Stuck=0;
        if(mu<=0||touch.Length!=p.Length)return 0;
        mu=Math.Min(mu,1);
        for(int i=0;i<p.Length;i++){
            int si=touch[i];if(si<0||w[i]==0)continue;
            var s=Segments[si];if(!s.Valid||!s.HasPrevious)continue;
            var x=Vector3.Transform(p[i]-s.T,Quaternion.Conjugate(s.R))/s.S;
            var was=s.Sp*Vector3.Transform(x,s.Rp)+s.Tp;
            var skin=p[i]-was;if(skin.LengthSquared()>.0025f)skin=Vector3.Normalize(skin)*.05f;
            var rel=(p[i]-prev[i])-skin;var n=touchNormal[i];
            var tangent=rel-n*Vector3.Dot(rel,n);
            p[i]-=tangent*mu;Stuck++;
        }
        return Stuck;
    }
}
