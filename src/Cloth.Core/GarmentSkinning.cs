using System.Numerics;
namespace XIVClothPhysics;

// CPU diagnostic LBS: Havok reference-local hierarchy -> model-space inverse bind
// candidate. Not proof of equivalence to the game's render skinning matrices.
public static class GarmentSkinning {
    public readonly record struct BonePose(string Name,int Parent,Vector3 Position,Quaternion Rotation,Vector3 Scale);
    public readonly record struct Influence(int Bone,float Weight);
    static bool Finite(Vector3 v)=>float.IsFinite(v.LengthSquared());
    // 0.5.37: any number of weight/index elements. Byte widths by vertex type:
    // 5 UByte4 / 8 NByte4 = 4 bytes, 17 UShort4 = 8 bytes (Dawntrail 8-influence
    // layout: eight 8-bit weights / eight 8-bit indices). Influences are paired
    // in declaration order; weights are normalised by their byte sum.
    public static int InfluenceBytes(int type)=>type switch{5 or 8=>4,17=>8,_=>0};
    public static Influence[][] DecodeElements(ReadOnlySpan<byte> vb,int count,(long Offset,int Stride,int Type)[] weightElements,(long Offset,int Stride,int Type)[] indexElements,int paletteCount){
        if(count<1||count>BodySurface.MaxVertices||paletteCount<1||paletteCount>256||weightElements.Length==0||indexElements.Length==0)throw new ArgumentException("Invalid skin weight range");
        int wn=weightElements.Sum(e=>InfluenceBytes(e.Type)),inn=indexElements.Sum(e=>InfluenceBytes(e.Type));
        if(weightElements.Any(e=>InfluenceBytes(e.Type)==0)||indexElements.Any(e=>InfluenceBytes(e.Type)==0))throw new ArgumentException("Unsupported skin element type");
        if(wn!=inn||wn>16)throw new ArgumentException($"Skin weight/index count mismatch ({wn}/{inn})");
        foreach(var e in weightElements.Concat(indexElements))
            if(e.Offset<0||e.Stride<InfluenceBytes(e.Type)||e.Offset+(long)(count-1)*e.Stride+InfluenceBytes(e.Type)>vb.Length)throw new ArgumentException("Invalid skin weight range");
        var result=new Influence[count][];Span<int> wv=stackalloc int[16];Span<int> iv=stackalloc int[16];
        for(int v=0;v<count;v++){
            int k=0;foreach(var e in weightElements){int at=checked((int)(e.Offset+(long)v*e.Stride));for(int b=0;b<InfluenceBytes(e.Type);b++)wv[k++]=vb[at+b];}
            k=0;foreach(var e in indexElements){int at=checked((int)(e.Offset+(long)v*e.Stride));for(int b=0;b<InfluenceBytes(e.Type);b++)iv[k++]=vb[at+b];}
            int sum=0;var map=new Dictionary<int,int>();
            for(int j=0;j<wn;j++){
                int weight=wv[j],bone=iv[j];sum+=weight;if(weight==0)continue;
                if(bone>=paletteCount)throw new ArgumentException("Skin palette index out of range");
                map[bone]=map.GetValueOrDefault(bone)+weight;
            }
            if(sum<200||sum>300)throw new ArgumentException("Invalid normalized skin weight sum");
            result[v]=map.Select(x=>new Influence(x.Key,(float)x.Value/sum)).ToArray();
        }
        return result;
    }
    public static Influence[][] Decode(ReadOnlySpan<byte> vb,int count,long wo,int ws,long io,int ins,int paletteCount){
        if(count<1||count>BodySurface.MaxVertices||paletteCount<1||paletteCount>256||wo<0||io<0||ws<4||ins<4||
           wo>vb.Length||io>vb.Length||wo+(long)(count-1)*ws+4>vb.Length||io+(long)(count-1)*ins+4>vb.Length)
            throw new ArgumentException("Invalid skin weight range");
        var result=new Influence[count][];
        for(int i=0;i<count;i++){
            int w=checked((int)(wo+(long)i*ws)),j=checked((int)(io+(long)i*ins));int sum=0;
            var map=new Dictionary<int,int>();
            for(int k=0;k<4;k++){
                int weight=vb[w+k],bone=vb[j+k];sum+=weight;if(weight==0)continue;
                if(bone>=paletteCount)throw new ArgumentException("Skin palette index out of range");
                map[bone]=map.GetValueOrDefault(bone)+weight;
            }
            if(sum<253||sum>257)throw new ArgumentException("Invalid normalized skin weight sum");
            result[i]=map.Select(x=>new Influence(x.Key,(float)x.Value/sum)).ToArray();
        }
        return result;
    }
    static Matrix4x4 Matrix(BonePose b,bool reference){
        float q=b.Rotation.LengthSquared();
        if(!Finite(b.Position)||b.Position.LengthSquared()>10000||!Finite(b.Scale)||
           b.Scale.X<.05f||b.Scale.Y<.05f||b.Scale.Z<.05f||b.Scale.X>10||b.Scale.Y>10||b.Scale.Z>10||
           !float.IsFinite(q)||q<.98f||q>1.02f)throw new ArgumentException("Invalid skin transform: "+b.Name);
        if(reference&&(MathF.Abs(b.Scale.X-b.Scale.Y)>.001f||MathF.Abs(b.Scale.X-b.Scale.Z)>.001f))
            throw new ArgumentException("Nonuniform reference scale not supported: "+b.Name);
        return Matrix4x4.CreateScale(b.Scale)*Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(b.Rotation))*Matrix4x4.CreateTranslation(b.Position);
    }
    public static Matrix4x4[] BindModel(BonePose[] reference){
        if(reference.Length<1||reference.Length>1024)throw new ArgumentException("Invalid reference bone count");
        var result=new Matrix4x4[reference.Length];var state=new byte[reference.Length];
        Matrix4x4 Visit(int i){
            if(i<0||i>=reference.Length||state[i]==1)throw new ArgumentException("Invalid/cyclic reference hierarchy");
            if(state[i]==2)return result[i];
            state[i]=1;var b=reference[i];if(b.Parent< -1)throw new ArgumentException("Invalid parent");
            var m=Matrix(b,true);if(b.Parent>=0)m*=Visit(b.Parent);
            result[i]=m;state[i]=2;return m;
        }
        for(int i=0;i<reference.Length;i++)Visit(i);
        return result;
    }
    // 0.5.48: optional racial pre-bone deformation (bind * D before skinning).
    static Matrix4x4 Deform(IReadOnlyDictionary<string,Matrix4x4>? deform,string name)=>deform!=null&&deform.TryGetValue(name,out var d)?d:Matrix4x4.Identity;
    // 0.5.56: the deformed bind shape, sum of w * (p * D_bone). No skeleton is
    // involved (0.5.53-0.5.55 passed the parent-local reference pose as a
    // model-space pose here, which scrambled the rest shape).
    public static Vector3[] DeformBind(Vector3[] points,Influence[][] weights,string[] palette,IReadOnlyDictionary<string,Matrix4x4> deform){
        if(points.Length!=weights.Length)throw new ArgumentException("Deform input mismatch");
        var result=new Vector3[points.Length];
        for(int i=0;i<points.Length;i++){
            var sum=Vector3.Zero;float total=0;
            foreach(var w in weights[i]){
                if(w.Bone<0||w.Bone>=palette.Length||w.Weight<=0)continue;
                sum+=Vector3.Transform(points[i],Deform(deform,palette[w.Bone]))*w.Weight;total+=w.Weight;
            }
            result[i]=total>1e-6f?sum/total:points[i];
        }
        return result;
    }
    static Matrix4x4[] PaletteMatrices(Influence[][] weights,string[] palette,BonePose[] reference,BonePose[] current,IReadOnlyDictionary<string,Matrix4x4>? deform=null){
        if(reference.Length!=current.Length||palette.Length<1)throw new ArgumentException("Skin rig mismatch");
        var bind=BindModel(reference);
        var names=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<reference.Length;i++){
            if(reference[i].Name!=current[i].Name||reference[i].Parent!=current[i].Parent)throw new ArgumentException("Skin rig identity mismatch");
            if(!names.TryAdd(reference[i].Name,i))throw new ArgumentException("Duplicate rig bone: "+reference[i].Name);
        }
        var used=weights.SelectMany(x=>x).Select(x=>x.Bone).Distinct().ToArray();
        var matrices=new Matrix4x4[palette.Length];
        foreach(int k in used){
            if(k<0||k>=palette.Length||!names.TryGetValue(palette[k],out int i))throw new ArgumentException("Missing weighted bone: "+(k>=0&&k<palette.Length?palette[k]:k.ToString()));
            if(!Matrix4x4.Invert(bind[i],out var inverse))throw new ArgumentException("Singular bind bone: "+palette[k]);
            matrices[k]=Deform(deform,palette[k])*inverse*Matrix(current[i],false);
        }
        return matrices;
    }
    // Undo the blended linear skin transform for a displacement (translation cancels).
    public static Vector3[] BindOffsets(Vector3[] delta,Influence[][] weights,string[] palette,BonePose[] reference,BonePose[] current,IReadOnlyDictionary<string,Matrix4x4>? deform=null){
        if(delta.Length!=weights.Length)throw new ArgumentException("Displacement count mismatch");
        var matrices=PaletteMatrices(weights,palette,reference,current,deform);
        var output=new Vector3[delta.Length];
        for(int i=0;i<delta.Length;i++){
            if(delta[i]==Vector3.Zero)continue;
            Matrix4x4 blend=default;
            foreach(var w in weights[i])blend+=matrices[w.Bone]*w.Weight;
            if(!Matrix4x4.Invert(blend,out var inverse))throw new ArgumentException("Singular blended skin transform");
            output[i]=Vector3.TransformNormal(delta[i],inverse);
            if(!Finite(output[i])||output[i].Length()>1||
                Vector3.Distance(Vector3.TransformNormal(output[i],blend),delta[i])>.0001f)
                throw new ArgumentException("Skin displacement inversion failed");
        }
        return output;
    }
    public static Vector3[] Skin(Vector3[] points,Influence[][] weights,string[] palette,BonePose[] reference,BonePose[] current,IReadOnlyDictionary<string,Matrix4x4>? deform=null){
        if(points.Length!=weights.Length||reference.Length!=current.Length||palette.Length<1)throw new ArgumentException("Skin input mismatch");
        var matrices=PaletteMatrices(weights,palette,reference,current,deform);
        var output=new Vector3[points.Length];
        for(int i=0;i<output.Length;i++){
            float sum=0;var p=Vector3.Zero;
            foreach(var w in weights[i]){
                if(!float.IsFinite(w.Weight)||w.Weight<=0)throw new ArgumentException("Invalid influence");
                p+=Vector3.Transform(points[i],matrices[w.Bone])*w.Weight;sum+=w.Weight;
            }
            if(MathF.Abs(sum-1)>.001f||!Finite(p)||p.LengthSquared()>10000)throw new ArgumentException("Invalid skinned vertex");
            output[i]=p;
        }
        return output;
    }
    // Body skin may weight bones the sampled base rig lacks (IVCS/extra bones).
    // Missing influences are dropped and the rest renormalized; a vertex left
    // with under half its weight is reported invalid instead of throwing.
    public static Vector3[] SkinTolerant(Vector3[] points,Influence[][] weights,string[] palette,BonePose[] reference,BonePose[] current,bool[] valid,out int missingBones,IReadOnlyDictionary<string,Matrix4x4>? deform=null){
        if(points.Length!=weights.Length||valid.Length!=points.Length||reference.Length!=current.Length||palette.Length<1)throw new ArgumentException("Skin input mismatch");
        var bind=BindModel(reference);
        var names=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<reference.Length;i++){
            if(reference[i].Name!=current[i].Name||reference[i].Parent!=current[i].Parent)throw new ArgumentException("Skin rig identity mismatch");
            names.TryAdd(reference[i].Name,i);
        }
        var matrices=new Matrix4x4[palette.Length];var found=new bool[palette.Length];missingBones=0;
        for(int k=0;k<palette.Length;k++){
            if(!names.TryGetValue(palette[k],out int i)){missingBones++;continue;}
            if(!Matrix4x4.Invert(bind[i],out var inverse))continue;
            // An out-of-range bone (e.g. extreme scaling) is dropped like a missing one.
            try{matrices[k]=Deform(deform,palette[k])*inverse*Matrix(current[i],false);found[k]=true;}catch(ArgumentException){missingBones++;}
        }
        var output=new Vector3[points.Length];
        for(int i=0;i<points.Length;i++){
            float sum=0;var p=Vector3.Zero;
            foreach(var w in weights[i]){
                if(w.Bone<0||w.Bone>=palette.Length||!found[w.Bone]||!float.IsFinite(w.Weight)||w.Weight<=0)continue;
                p+=Vector3.Transform(points[i],matrices[w.Bone])*w.Weight;sum+=w.Weight;
            }
            valid[i]=sum>=.5f;
            output[i]=valid[i]?p/sum:points[i];
            if(valid[i]&&(!Finite(output[i])||output[i].LengthSquared()>10000)){valid[i]=false;output[i]=points[i];}
        }
        return output;
    }
    public static Vector3[] MergeParticles(Vector3[] vertices,int[] map,int count,out float maxSeam){
        if(vertices.Length!=map.Length||count<1||count>GarmentXpbd.MaxNodes)throw new ArgumentException("Skin particle map mismatch");
        var result=new Vector3[count];var n=new int[count];var first=new Vector3[count];maxSeam=0;
        for(int i=0;i<map.Length;i++){
            int k=map[i];if(k<0||k>=count||!Finite(vertices[i]))throw new ArgumentException("Invalid skin particle");
            if(n[k]==0)first[k]=vertices[i];else maxSeam=Math.Max(maxSeam,Vector3.Distance(first[k],vertices[i]));
            result[k]+=vertices[i];n[k]++;
        }
        for(int i=0;i<count;i++){if(n[i]==0)throw new ArgumentException("Unmapped particle");result[i]/=n[i];}
        return result;
    }
}
