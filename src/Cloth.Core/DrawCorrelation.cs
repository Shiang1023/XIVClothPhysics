namespace XIVClothPhysics;
// File-side draw candidates, NOT runtime buffer descriptors or verified draw calls.
public readonly record struct DrawCandidate(int Lod,int Mesh,int Submesh,int Material,uint Start,uint Count,uint MeshStart) {
    public uint RelativeStart=>Start-MeshStart;
}
public static class DrawCorrelation {
    public static bool ValidRange(uint meshStart,uint meshCount,uint start,uint count)=>
        count>0&&count%3==0&&start>=meshStart&&(ulong)start+count<=(ulong)meshStart+meshCount;
    public static DrawCandidate[] Match(IEnumerable<DrawCandidate> candidates,uint count,uint? start,int lod=-1)=>
        candidates.Where(c=>(lod<0||c.Lod==lod)&&c.Count==count&&(!start.HasValue||start.Value==c.Start||start.Value==c.RelativeStart)).ToArray();
    public static string IndexFingerprint(ReadOnlySpan<byte> bytes)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
}
