namespace XIVClothPhysics;
public static class RenderSourceEvidence {
    static string Normalize(string value)=>value.Replace('\\','/');
    public static bool SamePath(string a,string b)=>string.Equals(Normalize(a),Normalize(b),StringComparison.OrdinalIgnoreCase);
    public static string[] FindActualPaths(IEnumerable<KeyValuePair<string,HashSet<string>>> resources,string gamePath)
        =>resources.Where(x=>x.Value!=null&&x.Value.Any(y=>SamePath(y,gamePath)))
            .Select(x=>x.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    // No filesystem I/O, network paths, or device namespace paths.
    public static bool IsLocalMdl(string path)=>path.Length>=7&&path.Length<=1024&&
        char.IsAsciiLetter(path[0])&&path[1]==':'&&(path[2]=='\\'||path[2]=='/')&&
        path.EndsWith(".mdl",StringComparison.OrdinalIgnoreCase)&&path.AsSpan(2).IndexOf(':')<0&&
        !path.Any(char.IsControl);
    public static string Verdict(string resolved,string[] actual,bool? fileEqual,int? prefixEqual){
        if(actual.Length!=1)return actual.Length==0?"Loaded path not reported":"Ambiguous loaded paths";
        if(!SamePath(resolved,actual[0]))return "Collection and loaded paths differ";
        if(fileEqual!=true)return fileEqual==false?"Preview differs from resolved file":"File equality unverified";
        if(prefixEqual!=MeshResourceEvidence.PrefixSize)return "File equal; live metadata unverified or different";
        return "Source evidence agrees; GPU binding unverified";
    }
}
