namespace XIVClothPhysics;
public static class VertexWeightEvidence {
    // D3D-style UBYTE4N weights and UBYTE4 indices. Other formats remain unsupported.
    public static Dictionary<int,(int Count,double Weight)> Summarize(ReadOnlySpan<byte> vb,int count,long wo,int ws,long io,int ins,int paletteCount){
        if(count<1||count>MeshGeometry.MaxVertices||paletteCount<1||paletteCount>256||wo<0||io<0||ws<4||ins<4||
           wo+(long)(count-1)*ws+4>vb.Length||io+(long)(count-1)*ins+4>vb.Length)throw new ArgumentException("Invalid weight range");
        var result=new Dictionary<int,(int Count,double Weight)>();
        for(int i=0;i<count;i++){
            int w=checked((int)(wo+(long)i*ws)),j=checked((int)(io+(long)i*ins));int sum=0;
            var vertex=new Dictionary<int,int>();
            for(int k=0;k<4;k++){
                int value=vb[w+k],index=vb[j+k];sum+=value;
                if(value==0)continue;if(index>=paletteCount)throw new ArgumentException("Bone index outside palette");
                vertex[index]=vertex.GetValueOrDefault(index)+value;
            }
            if(sum<253||sum>257)throw new ArgumentException("Unexpected normalized weight sum");
            foreach(var pair in vertex){
                var prior=result.GetValueOrDefault(pair.Key);result[pair.Key]=(prior.Count+1,prior.Weight+(double)pair.Value/sum);
            }
        }
        return result;
    }
}
