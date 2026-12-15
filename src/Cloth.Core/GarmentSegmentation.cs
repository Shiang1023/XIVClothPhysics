using System.Numerics;
namespace XIVClothPhysics;

// P2: split one garment mesh into the part the skirt bones move (simulated
// cloth) and leg skin / safety shorts (used as a body collider), from skin
// weights and connectivity only. No game access.
public sealed record SegmentationResult(bool[] Cloth,bool[] Body,int ClothFaces,int BodyFaces,int Islands,bool HasSkirtBones,string Summary,bool[]? Hanging=null,int HangingFaces=0);

public static class GarmentSegmentation {
    static bool IsSkirt(string n)=>n.StartsWith("j_sk_",StringComparison.Ordinal);
    static bool IsLeg(string n)=>n.StartsWith("j_asi",StringComparison.Ordinal)||n.StartsWith("iv_",StringComparison.Ordinal)&&BodySurfaceSource.IsLowerBodyBone(n);
    static bool IsHip(string n)=>n.StartsWith("j_kosi",StringComparison.Ordinal)||n=="j_sebo_a"||n=="n_hara";
    static bool IsChest(string n)=>n=="j_sebo_b"||n=="j_sebo_c"||n.StartsWith("j_mune",StringComparison.Ordinal)||n.StartsWith("j_sako",StringComparison.Ordinal);
    // 0.5.73: coat tails / long hems of a top that carry no skirt bones. The
    // game moves them rigidly with the pelvis, so sitting or striding drives
    // them through the legs. Vertices of a top (the mesh has chest/spine
    // weights) that hang well below the waist on hip bones only, with little
    // leg weight, are simulated; the rest of the top stays on the game skin.
    public static bool[]? HangingVertices(Vector3[] points,GarmentSkinning.Influence[][] weights,string[] palette,float clothFace=.2f){
        if(points.Length!=weights.Length||points.Length==0)return null;
        var skirt=palette.Select(IsSkirt).ToArray();var leg=palette.Select(IsLeg).ToArray();var hip=palette.Select(IsHip).ToArray();var chest=palette.Select(IsChest).ToArray();
        float Sum(GarmentSkinning.Influence[] w,bool[] mask)=>w.Where(x=>x.Bone>=0&&x.Bone<mask.Length&&mask[x.Bone]).Sum(x=>x.Weight);
        var hipY=new List<float>();var chestY=new List<float>();
        for(int i=0;i<points.Length;i++){
            if(Sum(weights[i],hip)>=.5f)hipY.Add(points[i].Y);
            if(Sum(weights[i],chest)>=.5f)chestY.Add(points[i].Y);
        }
        if(hipY.Count<8||chestY.Count<8)return null;
        hipY.Sort();chestY.Sort();
        float waist=hipY[(int)(.9f*(hipY.Count-1))],chestMid=chestY[chestY.Count/2];
        if(chestMid-waist<.05f)return null;
        float cut=waist-.5f*(chestMid-waist);
        var result=new bool[points.Length];float lo=float.MaxValue;int n=0;
        for(int i=0;i<points.Length;i++){
            var w=weights[i];
            if(points[i].Y<cut&&Sum(w,hip)>=.5f&&Sum(w,leg)<.3f&&Sum(w,skirt)<clothFace){result[i]=true;n++;lo=MathF.Min(lo,points[i].Y);}
        }
        return n>=6&&cut-lo>=.03f?result:null;
    }
    // 0.5.74: faces of a leg-hugging garment (stockings, tights, boot shafts,
    // shorts): mostly moved by the leg bones and not by skirt bones. Used as
    // body collider for the worn legs / feet models.
    public static bool[] LegFaces(int[] indices,GarmentSkinning.Influence[][] weights,string[] palette,float legMin=.5f,float clothFace=.2f){
        var skirt=palette.Select(IsSkirt).ToArray();var leg=palette.Select(IsLeg).ToArray();
        float Sum(GarmentSkinning.Influence[] w,bool[] mask)=>w.Where(x=>x.Bone>=0&&x.Bone<mask.Length&&mask[x.Bone]).Sum(x=>x.Weight);
        var l=weights.Select(w=>Sum(w,leg)).ToArray();var s=weights.Select(w=>Sum(w,skirt)).ToArray();
        var result=new bool[indices.Length/3];
        for(int f=0;f<result.Length;f++){
            int a=indices[3*f],b=indices[3*f+1],c=indices[3*f+2];
            if(a<0||b<0||c<0||a>=weights.Length||b>=weights.Length||c>=weights.Length)continue;
            result[f]=(l[a]+l[b]+l[c])/3>=legMin&&(s[a]+s[b]+s[c])/3<clothFace;
        }
        return result;
    }
    public static SegmentationResult Classify(Vector3[] points,int[] indices,GarmentSkinning.Influence[][] weights,string[] palette,
        float clothFace=.2f,float legFace=.05f,bool hangingParts=true){
        if(points.Length!=weights.Length||indices.Length%3!=0||indices.Any(i=>i<0||i>=points.Length))throw new ArgumentException("Segmentation input mismatch");
        int faces=indices.Length/3;
        var skirtBone=palette.Select(IsSkirt).ToArray();var legBone=palette.Select(IsLeg).ToArray();var hipBone=palette.Select(IsHip).ToArray();
        float Sum(GarmentSkinning.Influence[] w,bool[] mask)=>w.Where(x=>x.Bone>=0&&x.Bone<mask.Length&&mask[x.Bone]).Sum(x=>x.Weight);
        var s=weights.Select(w=>Sum(w,skirtBone)).ToArray();
        var l=weights.Select(w=>Sum(w,legBone)).ToArray();
        var c=weights.Select(w=>Sum(w,hipBone)).ToArray();
        bool hasSkirt=s.Any(x=>x>clothFace);
        var cloth=new bool[faces];var body=new bool[faces];
        var hanging=hangingParts?HangingVertices(points,weights,palette,clothFace):null;
        if(!hasSkirt&&hanging==null)return new(cloth,body,0,0,0,false,"No j_sk_ skirt-bone weights: automatic split unavailable (select manually)");
        // Islands over position-welded vertices, so UV seams do not split a panel.
        var weld=new Dictionary<(int,int,int),int>();var root=new int[points.Length];
        for(int i=0;i<points.Length;i++){
            var key=((int)MathF.Round(points[i].X*20000),(int)MathF.Round(points[i].Y*20000),(int)MathF.Round(points[i].Z*20000));
            if(!weld.TryGetValue(key,out int r)){r=i;weld.Add(key,i);}root[i]=r;
        }
        var parent=Enumerable.Range(0,points.Length).ToArray();
        int Find(int x){while(parent[x]!=x){parent[x]=parent[parent[x]];x=parent[x];}return x;}
        void Union(int a,int b){a=Find(a);b=Find(b);if(a!=b)parent[a]=b;}
        for(int i=0;i<points.Length;i++)Union(i,root[i]);
        for(int f=0;f<faces;f++){Union(indices[3*f],indices[3*f+1]);Union(indices[3*f],indices[3*f+2]);}
        var faceIsland=new int[faces];var islandCloth=new Dictionary<int,int>();var islandTotal=new Dictionary<int,int>();
        var faceSkirt=new bool[faces];var faceLeg=new bool[faces];var faceBodyish=new bool[faces];
        for(int f=0;f<faces;f++){
            int a=indices[3*f],b=indices[3*f+1],d=indices[3*f+2];
            int isl=Find(a);faceIsland[f]=isl;
            // Face averages: a skirt panel is moved by skirt bones; safety shorts
            // and leg skin carry leg-bone weight; a waistband is hip-only.
            float fs=(s[a]+s[b]+s[d])/3,fl=(l[a]+l[b]+l[d])/3,fc=(c[a]+c[b]+c[d])/3;
            faceSkirt[f]=fs>=clothFace;
            faceLeg[f]=!faceSkirt[f]&&fl>=legFace;
            faceBodyish[f]=!faceSkirt[f]&&fl+fc>=.6f;
            islandTotal[isl]=islandTotal.GetValueOrDefault(isl)+1;
            if(faceSkirt[f])islandCloth[isl]=islandCloth.GetValueOrDefault(isl)+1;
        }
        // Islands mostly moved by skirt bones are cloth; inside them, faces that
        // follow the legs instead (shorts sewn to the skirt, leg skin) become
        // the body collider, while hip-only waistband faces stay cloth (pinned
        // later). Other islands are shorts / leg skin: collider where weighted.
        for(int f=0;f<faces;f++){
            int isl=faceIsland[f];float frac=(float)islandCloth.GetValueOrDefault(isl)/islandTotal[isl];
            if(frac>=.4f){if(faceLeg[f])body[f]=true;else cloth[f]=true;}
            else if(faceSkirt[f]&&frac>=.15f)cloth[f]=true;
            else if(faceBodyish[f])body[f]=true;
        }
        int hangingFaces=0;
        if(hanging!=null)for(int f=0;f<faces;f++){
            int a=indices[3*f],b=indices[3*f+1],d=indices[3*f+2];
            if(cloth[f]||faceLeg[f]||!(hanging[a]||hanging[b]||hanging[d]))continue;
            cloth[f]=true;body[f]=false;hangingFaces++;
        }
        int nc=cloth.Count(x=>x),nb=body.Count(x=>x),islands=islandTotal.Count;
        string summary=$"Auto split: cloth {nc}/{faces} faces"+(hangingFaces>0?$" (hanging hem without skirt bones {hangingFaces})":"")+$", body collider {nb}, other {faces-nc-nb}, islands {islands}";
        return new(cloth,body,nc,nb,islands,true,summary,hanging,hangingFaces);
    }
}
