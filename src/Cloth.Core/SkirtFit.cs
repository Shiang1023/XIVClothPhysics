using System.Numerics;

namespace XIVClothPhysics;

public static class SkirtFit {
    // Vertices the skirt bones barely move (waistband, body-weighted parts)
    // are pinned; the rest is simulated. Returns null when that split is
    // unusable (no pins or nothing free), so the caller can fall back.
    // 0.5.73: vertices marked free (hanging hem without skirt bones) are not pinned.
    public static bool[]? WeightPins(string[] palette,GarmentSkinning.Influence[][] weights,float threshold=.35f,bool[]? free=null){
        if(weights.Length==0)return null;
        var skirt=palette.Select(n=>n.StartsWith("j_sk_",StringComparison.Ordinal)).ToArray();
        var pins=weights.Select((w,i)=>!(free!=null&&i<free.Length&&free[i])&&w.Where(x=>x.Bone>=0&&x.Bone<skirt.Length&&skirt[x.Bone]).Sum(x=>x.Weight)<threshold).ToArray();
        int pinned=pins.Count(x=>x);
        return pinned==0||pinned==pins.Length?null:pins;
    }
    // 0.5.41: rigid fit per skirt bone: translation t plus a small rotation w
    // about the bone head c. Linearised skinning of the offset:
    //   d_i ~= sum_b w_ib (t_b + w_b x (v_i - c_b))
    // Solved as one dense least-squares system (6 unknowns per bone). Rotation
    // is cheap and translation expensive, so panels hinge at the waist and
    // flare at the hem instead of sliding as a whole.
    public readonly record struct BoneMotion(Vector3 Translation,Vector3 Rotation){
        public Quaternion Quaternion{get{float a=Rotation.Length();return a<1e-7f?Quaternion.Identity:Quaternion.CreateFromAxisAngle(Rotation/a,a);}}
    }
    public static Dictionary<string,BoneMotion> FitRigid(string[] palette,GarmentSkinning.Influence[][] weights,Vector3[] target,Vector3[] vertex,
        IReadOnlyDictionary<string,Vector3> head,float translationCost=.2f,float rotationCost=.002f,float[]? vertexWeight=null){
        var result=new Dictionary<string,BoneMotion>(StringComparer.Ordinal);
        if(target.Length!=weights.Length||vertex.Length!=weights.Length||vertexWeight!=null&&vertexWeight.Length!=weights.Length)return result;
        var index=new int[palette.Length];Array.Fill(index,-1);var names=new List<string>();
        for(int i=0;i<palette.Length;i++){
            if(!palette[i].StartsWith("j_sk_",StringComparison.Ordinal)||!head.ContainsKey(palette[i]))continue;
            int k=names.IndexOf(palette[i]);if(k<0){k=names.Count;names.Add(palette[i]);}index[i]=k;
        }
        int n=names.Count*6;if(n==0||n>600)return result;
        var A=new double[n,n];var r=new double[n];var diag=new double[names.Count];
        Span<double> J=stackalloc double[18];Span<double> K=stackalloc double[18];
        // J = w [I | -skew(rel)] (3x6), row-major.
        static void Jac(Span<double> m,float w,Vector3 rel){
            m.Clear();
            m[0]=w;m[7]=w;m[14]=w;
            // -skew(rel) = [[0, rz, -ry],[-rz,0,rx],[ry,-rx,0]]
            m[3]=0;m[4]=w*rel.Z;m[5]=-w*rel.Y;
            m[9]=-w*rel.Z;m[10]=0;m[11]=w*rel.X;
            m[15]=w*rel.Y;m[16]=-w*rel.X;m[17]=0;
        }
        for(int i=0;i<weights.Length;i++){
            float vw=vertexWeight?[i]??1;if(!(vw>0))continue;
            foreach(var a in weights[i]){
                int ka=a.Bone>=0&&a.Bone<index.Length?index[a.Bone]:-1;if(ka<0)continue;
                Jac(J,a.Weight,vertex[i]-head[names[ka]]);diag[ka]+=a.Weight*a.Weight;
                for(int c=0;c<6;c++)r[6*ka+c]+=vw*(J[c]*target[i].X+J[6+c]*target[i].Y+J[12+c]*target[i].Z);
                foreach(var b in weights[i]){
                    int kb=b.Bone>=0&&b.Bone<index.Length?index[b.Bone]:-1;if(kb<0)continue;
                    Jac(K,b.Weight,vertex[i]-head[names[kb]]);
                    for(int p=0;p<6;p++)for(int q=0;q<6;q++)A[6*ka+p,6*kb+q]+=vw*(J[p]*K[q]+J[6+p]*K[6+q]+J[12+p]*K[12+q]);
                }
            }
        }
        for(int k=0;k<names.Count;k++){
            double scale=Math.Max(diag[k],1e-6);
            for(int c=0;c<3;c++){A[6*k+c,6*k+c]+=translationCost*scale;A[6*k+3+c,6*k+3+c]+=rotationCost*scale;}
        }
        var x=SolveSpd(A,r);if(x==null)return result;
        for(int k=0;k<names.Count;k++){
            if(diag[k]<=0)continue;
            var t=new Vector3((float)x[6*k],(float)x[6*k+1],(float)x[6*k+2]);
            var w=new Vector3((float)x[6*k+3],(float)x[6*k+4],(float)x[6*k+5]);
            if(!float.IsFinite(t.LengthSquared()+w.LengthSquared()))return new();
            if(t.Length()>.3f)t*=.3f/t.Length();
            if(w.Length()>1.2f)w*=1.2f/w.Length();
            result[names[k]]=new(t,w);
        }
        return result;
    }
    // Offset each vertex gets from a fit (same linearisation as the solve).
    public static Vector3[] Predict(string[] palette,GarmentSkinning.Influence[][] weights,Vector3[] vertex,IReadOnlyDictionary<string,Vector3> head,IReadOnlyDictionary<string,BoneMotion> fit){
        var result=new Vector3[weights.Length];
        for(int i=0;i<weights.Length;i++)foreach(var a in weights[i]){
            if(a.Bone<0||a.Bone>=palette.Length||!fit.TryGetValue(palette[a.Bone],out var m)||!head.TryGetValue(palette[a.Bone],out var c))continue;
            result[i]+=a.Weight*(m.Translation+Vector3.Cross(m.Rotation,vertex[i]-c));
        }
        return result;
    }
    static double[]? SolveSpd(double[,] A,double[] b){
        int n=b.Length;var L=new double[n,n];
        for(int i=0;i<n;i++)for(int j=0;j<=i;j++){
            double sum=A[i,j];for(int k=0;k<j;k++)sum-=L[i,k]*L[j,k];
            if(i==j){if(sum<=1e-12)return null;L[i,i]=Math.Sqrt(sum);}else L[i,j]=sum/L[j,j];
        }
        var y=new double[n];
        for(int i=0;i<n;i++){double sum=b[i];for(int k=0;k<i;k++)sum-=L[i,k]*y[k];y[i]=sum/L[i,i];}
        var x=new double[n];
        for(int i=n-1;i>=0;i--){double sum=y[i];for(int k=i+1;k<n;k++)sum-=L[k,i]*x[k];x[i]=sum/L[i,i];}
        return x;
    }
    // Fit translations jointly. A vertex shared by several bones contributes
    // off-diagonal terms, especially along the border between skirt panels.
    public static Dictionary<string,Vector3> Fit(string[] palette,GarmentSkinning.Influence[][] weights,Vector3[] target){
        var result=new Dictionary<string,Vector3>(StringComparer.Ordinal);
        if(target.Length!=weights.Length)return result;
        var index=new int[palette.Length];
        Array.Fill(index,-1);
        var names=new List<string>();
        for(int i=0;i<palette.Length;i++){
            if(!palette[i].StartsWith("j_sk_",StringComparison.Ordinal))continue;
            int k=names.IndexOf(palette[i]);
            if(k<0){k=names.Count;names.Add(palette[i]);}
            index[i]=k;
        }
        int count=names.Count;
        var gram=new float[count,count];
        var rhs=new Vector3[count];
        for(int i=0;i<weights.Length;i++){
            foreach(var a in weights[i]){
                int row=index[a.Bone];
                if(row<0)continue;
                rhs[row]+=a.Weight*target[i];
                foreach(var b in weights[i]){
                    int col=index[b.Bone];
                    if(col>=0)gram[row,col]+=a.Weight*b.Weight;
                }
            }
        }
        var shifts=new Vector3[count];
        for(int pass=0;pass<32;pass++){
            float maxChange=0;
            for(int k=0;k<count;k++){
                if(gram[k,k]<=0)continue;
                var residual=rhs[k];
                for(int j=0;j<count;j++)if(j!=k)residual-=gram[k,j]*shifts[j];
                var next=residual/(gram[k,k]+.02f);
                float length=next.Length();
                if(!float.IsFinite(length))return new();
                if(length>.30f)next*=.30f/length;
                maxChange=Math.Max(maxChange,Vector3.DistanceSquared(next,shifts[k]));
                shifts[k]=next;
            }
            if(maxChange<1e-10f)break;
        }
        for(int k=0;k<count;k++)if(gram[k,k]>0)result[names[k]]=shifts[k];
        return result;
    }
}
