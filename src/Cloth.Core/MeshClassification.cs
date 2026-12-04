using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
namespace XIVClothPhysics;
public enum MeshRole { Unknown, Body, EquipmentCandidate, Cloth, Rigid }
public static class MeshClassification {
    public static string ReadString(ReadOnlySpan<byte> table,uint offset){
        if(offset>=(uint)table.Length)return "";
        var tail=table[(int)offset..];int end=tail.IndexOf((byte)0);
        if(end<1||end>1024)return "";
        try{var s=new UTF8Encoding(false,true).GetString(tail[..end]);return s.Any(char.IsControl)?"":s;}catch{return "";}
    }
    public static MeshRole Suggest(string material){
        string name=material.Replace('\\','/').Split('/').Last().ToLowerInvariant();
        if(Regex.IsMatch(name,@"^mt_c[0-9]{4}b[0-9]{4}(?:_[a-z0-9]+)*\.mtrl$"))return MeshRole.Body;
        if(Regex.IsMatch(name,@"^mt_(?:c[0-9]{4})?e[0-9]{4}_(?:met|top|glv|dwn|sho)(?:_[a-z0-9]+)*\.mtrl$"))return MeshRole.EquipmentCandidate;
        return MeshRole.Unknown;
    }
    public static float Weight(float y,float low,float high,float fixedFraction){
        if(!float.IsFinite(y)||!float.IsFinite(low)||!float.IsFinite(high)||!float.IsFinite(fixedFraction)||high-low<.0001f)return 0;
        float u=Math.Clamp((high-y)/(high-low),0,1),anchor=Math.Clamp(fixedFraction,0,.95f);
        return Math.Clamp((u-anchor)/(1-anchor),0,1);
    }
    public static Vector3 Preview(Vector3 rest,MeshRole role,bool enabled,float low,float high,float fixedFraction,float amplitude,int mode,float phase){
        if(role!=MeshRole.Cloth||!enabled||mode==0)return rest;
        float w=Weight(rest.Y,low,high,fixedFraction);
        if(w==0)return rest;
        return mode switch{
            1=>rest+new Vector3(0,0,MathF.Sin(rest.X*18+phase)*amplitude*w),
            2=>rest+new Vector3(0,amplitude*w,0),
            3=>rest+new Vector3(rest.X*amplitude*3*w,0,rest.Z*amplitude*3*w),
            _=>rest};
    }
}
