using System.Numerics;
namespace XIVClothPhysics;
public static class SkirtFit {
    // Regularized weighted least squares for independent model-space skirt translations.
    // Brio's DontPropagate applies the fitted shifts without moving leg bones.
    public static Dictionary<string,Vector3> Fit(string[] palette,GarmentSkinning.Influence[][] weights,Vector3[] target){
        var result=new Dictionary<string,Vector3>(StringComparer.Ordinal);
        if(target.Length!=weights.Length)return result;
        var sums=new Vector3[palette.Length];var norm=new float[palette.Length];
        var shifts=new Vector3[palette.Length];
        var use=palette.Select(n=>n.StartsWith("j_sk_",StringComparison.Ordinal)).ToArray();
        for(int pass=0;pass<8;pass++){
            Array.Clear(sums);Array.Clear(norm);
            for(int i=0;i<target.Length;i++){
                Vector3 predicted=default;float total=0;
                foreach(var w in weights[i])if(use[w.Bone]){predicted+=w.Weight*shifts[w.Bone];total+=w.Weight;}
                foreach(var w in weights[i])if(use[w.Bone]){
                    sums[w.Bone]+=w.Weight*(target[i]-predicted);
                    norm[w.Bone]+=w.Weight*total;
                }
            }
            for(int k=0;k<shifts.Length;k++)if(norm[k]>0){
                shifts[k]+=(sums[k]-.02f*shifts[k])/(norm[k]+.02f);
                float length=shifts[k].Length();
                if(!float.IsFinite(length))return new();
                if(length>.30f)shifts[k]*=.30f/length;
            }
        }
        for(int k=0;k<shifts.Length;k++)if(norm[k]>0)result[palette[k]]=shifts[k];
        return result;
    }
}
