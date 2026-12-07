using System.Numerics;

namespace XIVClothPhysics;

public static class SkirtFit {
    // Vertices the skirt bones barely move (waistband, body-weighted parts)
    // are pinned; the rest is simulated. Returns null when that split is
    // unusable (no pins or nothing free), so the caller can fall back.
    public static bool[]? WeightPins(string[] palette,GarmentSkinning.Influence[][] weights,float threshold=.35f){
        if(weights.Length==0)return null;
        var skirt=palette.Select(n=>n.StartsWith("j_sk_",StringComparison.Ordinal)).ToArray();
        var pins=weights.Select(w=>w.Where(x=>x.Bone>=0&&x.Bone<skirt.Length&&skirt[x.Bone]).Sum(x=>x.Weight)<threshold).ToArray();
        int pinned=pins.Count(x=>x);
        return pinned==0||pinned==pins.Length?null:pins;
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
