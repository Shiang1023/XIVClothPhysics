using System.Buffers.Binary;
using System.Numerics;
namespace XIVClothPhysics;

// P3 (0.5.46): CPU side of writing positions straight into the GPU vertex
// buffer of one LOD. The game's buffer mirrors the MDL LOD vertex data, padded
// to a multiple of 128 bytes (probe: 30888 -> 30976, 10000 -> 10112).
public static class GpuVertexPatch {
    public static uint Aligned(uint size)=>(size+127u)&~127u;
    public static bool MatchesLod(uint byteWidth,uint mdlSize)=>mdlSize>0&&(byteWidth==mdlSize||byteWidth==Aligned(mdlSize));
    // First differing byte in [0, mdl.Length), -1 if the GPU copy holds the MDL data.
    public static int FirstMismatch(ReadOnlySpan<byte> gpu,ReadOnlySpan<byte> mdl){
        if(gpu.Length<mdl.Length)return Math.Max(0,gpu.Length);
        for(int i=0;i<mdl.Length;i++)if(gpu[i]!=mdl[i])return i;
        return -1;
    }
    // Writes bind-space positions (type 2 = Float3, 14 = Half4 keeping W)
    // at vertexOffset + i*stride + positionOffset, LOD-buffer relative.
    // Only vertices with write[i] (or all, when null) are touched.
    public static int WritePositions(Span<byte> buffer,int vertexOffset,int stride,int positionOffset,int type,Vector3[] positions,bool[]? write=null){
        int width=type switch{2=>4,14=>2,_=>0};
        if(width==0)throw new ArgumentException("Unsupported position type "+type);
        if(vertexOffset<0||positionOffset<0||stride<3*width||positionOffset+3*width>stride||positions.Length==0||
           write!=null&&write.Length!=positions.Length||(long)vertexOffset+(long)(positions.Length-1)*stride+positionOffset+3*width>buffer.Length)
            throw new ArgumentException("Position stream outside the GPU buffer");
        int changed=0;
        for(int i=0;i<positions.Length;i++){
            if(write!=null&&!write[i])continue;
            var p=positions[i];
            if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||p.LengthSquared()>10000)throw new ArgumentException("Invalid position");
            var dst=buffer.Slice(vertexOffset+i*stride+positionOffset,3*width);
            for(int axis=0;axis<3;axis++){
                if(width==2)BinaryPrimitives.WriteUInt16LittleEndian(dst[(axis*2)..],BitConverter.HalfToUInt16Bits((Half)p[axis]));
                else BinaryPrimitives.WriteSingleLittleEndian(dst[(axis*4)..],p[axis]);
            }
            changed++;
        }
        return changed;
    }
    public static Vector3 ReadPosition(ReadOnlySpan<byte> buffer,int vertexOffset,int stride,int positionOffset,int type,int index){
        int at=vertexOffset+index*stride+positionOffset;
        if(type==14)return new((float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(buffer[at..])),
            (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(buffer[(at+2)..])),
            (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(buffer[(at+4)..])));
        if(type==2)return new(BinaryPrimitives.ReadSingleLittleEndian(buffer[at..]),BinaryPrimitives.ReadSingleLittleEndian(buffer[(at+4)..]),BinaryPrimitives.ReadSingleLittleEndian(buffer[(at+8)..]));
        throw new ArgumentException("Unsupported position type "+type);
    }
    // Visible test shape: masked vertices pushed out horizontally from the
    // cloth's vertical axis, nothing at the top of the cloth, full amount at the hem.
    public static Vector3[] Flare(Vector3[] points,bool[] mask,float amount){
        if(points.Length!=mask.Length)throw new ArgumentException("Mask mismatch");
        var result=(Vector3[])points.Clone();
        float top=float.MinValue,bottom=float.MaxValue;var center=Vector2.Zero;int n=0;
        for(int i=0;i<points.Length;i++)if(mask[i]){top=Math.Max(top,points[i].Y);bottom=Math.Min(bottom,points[i].Y);center+=new Vector2(points[i].X,points[i].Z);n++;}
        if(n==0)return result;
        center/=n;float height=Math.Max(top-bottom,.01f);
        for(int i=0;i<points.Length;i++){
            if(!mask[i])continue;
            var radial=new Vector2(points[i].X,points[i].Z)-center;float length=radial.Length();
            if(length<1e-4f)continue;
            float t=Math.Clamp((top-points[i].Y)/height,0,1);
            var push=radial/length*(amount*t);
            result[i]+=new Vector3(push.X,0,push.Y);
        }
        return result;
    }
    // 0.5.47: vertices the solver does not own (inner layer, hem thickness,
    // shape-key copies, other skirt meshes) follow the nearest solver
    // vertices in bind space, inverse-distance weighted.
    public readonly record struct Follow(int[] Sources,float[] Weights);
    public static Follow?[] BuildFollowers(Vector3[] sources,Vector3[] targets,bool[] eligible,float radius=.08f,int k=4,bool[]? sourceMask=null){
        if(eligible.Length!=targets.Length||k<1||k>8||sourceMask!=null&&sourceMask.Length!=sources.Length)throw new ArgumentException("Follower input mismatch");
        var result=new Follow?[targets.Length];float r2=radius*radius;
        Span<int> best=stackalloc int[8];Span<float> bestD=stackalloc float[8];
        for(int t=0;t<targets.Length;t++){
            if(!eligible[t])continue;
            int n=0;
            for(int s=0;s<sources.Length;s++){
                if(sourceMask!=null&&!sourceMask[s])continue;
                float d=Vector3.DistanceSquared(targets[t],sources[s]);
                if(d>r2||n==k&&d>=bestD[n-1])continue;
                int at=n<k?n++:k-1;
                while(at>0&&bestD[at-1]>d){best[at]=best[at-1];bestD[at]=bestD[at-1];at--;}
                best[at]=s;bestD[at]=d;
            }
            if(n==0)continue;
            var ids=new int[n];var w=new float[n];float sum=0;
            for(int i=0;i<n;i++){ids[i]=best[i];float d=MathF.Sqrt(bestD[i])+.01f;w[i]=1/(d*d);sum+=w[i];}
            for(int i=0;i<n;i++)w[i]/=sum;
            result[t]=new(ids,w);
        }
        return result;
    }
    public static Vector3 Blend(Follow f,Vector3[] delta){var v=Vector3.Zero;for(int i=0;i<f.Sources.Length;i++)v+=delta[f.Sources[i]]*f.Weights[i];return v;}
    // 0.5.47: the solver keeps vertices out of the body, but a large triangle
    // can still cut through a thigh between its vertices. Face centres and
    // edge midpoints are checked too; where one is inside the skin (deeper
    // than the same spot of the unsimulated skirt, so modelled clipping is
    // tolerated) its movable vertices are pushed out along the skin normal.
    // 0.5.49: a push may switch on and off between frames (a sample right at the
    // skin), which flickers. Rise at once, fade out over a few frames.
    public static void HoldPush(Vector3[] push,Vector3[] memory,float decay=.85f){
        if(push.Length!=memory.Length)throw new ArgumentException("Push memory mismatch");
        for(int i=0;i<push.Length;i++){
            var faded=memory[i]*decay;
            memory[i]=push[i].LengthSquared()>=faded.LengthSquared()?push[i]:faded.LengthSquared()<1e-10f?Vector3.Zero:faded;
            push[i]=memory[i];
        }
    }
    // 0.5.53: pleats fold layers on top of each other. Pushing one layer and
    // not the one lying on it makes them swap depth (flicker), so a push is
    // shared with every movable vertex within radius (rest space), fading with distance.
    public static int[][] Neighbours(Vector3[] rest,float radius){
        float r2=radius*radius;var lists=new List<int>[rest.Length];
        for(int i=0;i<rest.Length;i++)lists[i]=[];
        for(int i=0;i<rest.Length;i++)for(int j=i+1;j<rest.Length;j++)
            if(Vector3.DistanceSquared(rest[i],rest[j])<r2){lists[i].Add(j);lists[j].Add(i);}
        return lists.Select(x=>x.ToArray()).ToArray();
    }
    public static void SpreadPush(Vector3[] push,Vector3[] rest,int[][] neighbours,bool[] movable,float radius){
        if(push.Length!=rest.Length||neighbours.Length!=rest.Length||movable.Length!=rest.Length)throw new ArgumentException("Spread input mismatch");
        var source=(Vector3[])push.Clone();
        for(int i=0;i<source.Length;i++){
            if(source[i]==Vector3.Zero)continue;
            foreach(int j in neighbours[i]){
                if(!movable[j])continue;
                float w=1-Vector3.Distance(rest[i],rest[j])/radius;if(w<=0)continue;
                var candidate=source[i]*w;
                if(candidate.LengthSquared()>push[j].LengthSquared())push[j]=candidate;
            }
        }
    }
    public delegate bool SkinProbe(Vector3 p,out float signed,out Vector3 normal);
    // 0.5.57: tolerance (per vertex, signed skin distance allowed in the bind
    // pose) replaces the posed rest check: with legs spread the bone-driven
    // skirt is itself inside the thigh, so comparing with it excused exactly
    // the clipping B is meant to fix.
    public static int PushFacesOut(Vector3[] current,Vector3[]? rest,int[] indices,bool[] movable,SkinProbe probe,float gap,out float maxPush,int iterations=2,bool requireAllMovable=false,float maxLift=float.PositiveInfinity,float[]? tolerance=null){
        if(rest!=null&&rest.Length!=current.Length||tolerance!=null&&tolerance.Length!=current.Length||movable.Length!=current.Length||indices.Length%3!=0)throw new ArgumentException("Face push input mismatch");
        maxPush=0;var pushed=new bool[current.Length];
        var len=new float[current.Length];var vec=new Vector3[current.Length];
        Span<int> verts=stackalloc int[3];
        for(int iteration=0;iteration<iterations;iteration++){
            Array.Clear(len);bool any=false;
            for(int f=0;f<indices.Length;f+=3){
                int a=indices[f],b=indices[f+1],c=indices[f+2];
                if(!movable[a]&&!movable[b]&&!movable[c]||requireAllMovable&&!(movable[a]&&movable[b]&&movable[c]))continue;
                for(int sample=0;sample<4;sample++){
                    int count;Vector3 p,q;
                    switch(sample){
                        case 0:p=(current[a]+current[b]+current[c])/3;q=rest==null?p:(rest[a]+rest[b]+rest[c])/3;verts[0]=a;verts[1]=b;verts[2]=c;count=3;break;
                        case 1:p=(current[a]+current[b])/2;q=rest==null?p:(rest[a]+rest[b])/2;verts[0]=a;verts[1]=b;count=2;break;
                        case 2:p=(current[b]+current[c])/2;q=rest==null?p:(rest[b]+rest[c])/2;verts[0]=b;verts[1]=c;count=2;break;
                        default:p=(current[c]+current[a])/2;q=rest==null?p:(rest[c]+rest[a])/2;verts[0]=c;verts[1]=a;count=2;break;
                    }
                    if(!probe(p,out float signed,out var normal)||signed>=gap)continue;
                    float allowed=gap;
                    if(tolerance!=null){for(int k=0;k<count;k++)allowed=Math.Min(allowed,tolerance[verts[k]]);}
                    else if(rest!=null&&probe(q,out float restSigned,out _))allowed=Math.Min(gap,restSigned);
                    float lift=allowed-signed;if(lift<=1e-4f||lift>maxLift)continue;   // a huge lift means the wrong side of the skin
                    for(int i=0;i<count;i++){int v=verts[i];if(movable[v]&&lift>len[v]){len[v]=lift;vec[v]=normal*lift;}}
                }
            }
            for(int v=0;v<current.Length;v++)if(len[v]>0){current[v]+=vec[v];pushed[v]=true;any=true;maxPush=Math.Max(maxPush,len[v]);}
            if(!any)break;
        }
        return pushed.Count(x=>x);
    }
}
