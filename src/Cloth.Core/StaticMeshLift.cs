using System.Buffers.Binary;
using System.Numerics;
namespace XIVClothPhysics;
public readonly record struct FileStreamRange(long Start,long Length) { public long End=>checked(Start+Length); }
public readonly record struct LiftStream(long Start,int Stride,int PositionOffset,int Count,int Type,bool[]? Mask=null);
public static class StaticMeshLift {
    public static bool ValidDisjoint(IEnumerable<FileStreamRange> ranges,int length){
        long previous=0;
        foreach(var r in ranges.OrderBy(r=>r.Start)){
            if(r.Start<previous||r.Length<=0||r.Start>length||r.Length>length-r.Start)return false;
            previous=r.End;
        }
        return true;
    }
    public static (byte[] Data,int Changed,int ChangedBytes) Apply(byte[] original,IReadOnlyList<LiftStream> targets,float amplitude,float anchor){
        if(original.Length==0||original.Length>64*1024*1024||targets.Count<1||targets.Count>128||
           !float.IsFinite(amplitude)||amplitude<=0||amplitude>.15f||!float.IsFinite(anchor)||anchor<0||anchor>.95f)
            throw new ArgumentException("Unsupported lift request");
        if(!ValidDisjoint(targets.Select(s=>new FileStreamRange(s.Start,(long)s.Stride*s.Count)),original.Length))
            throw new ArgumentException("Overlapping or invalid target streams");
        var output=(byte[])original.Clone();int changed=0,changedBytes=0;
        foreach(var s in targets){
            if(s.Mask!=null&&s.Mask.Length!=s.Count)throw new ArgumentException("Invalid vertex mask length");
            var points=MeshGeometry.DecodePositions(original,s.Start,s.Stride,s.PositionOffset,s.Count,s.Type);
            var relevant=points.Where((p,i)=>s.Mask==null||s.Mask[i]).ToArray();
            if(relevant.Length==0)throw new ArgumentException("Empty vertex mask");
            float low=relevant.Min(p=>p.Y),high=relevant.Max(p=>p.Y);
            int step=s.Type==14?2:4;
            for(int i=0;i<points.Length;i++){
                if(s.Mask!=null&&!s.Mask[i])continue;
                float weight=MeshClassification.Weight(points[i].Y,low,high,anchor);
                if(weight==0)continue;
                float y=points[i].Y+amplitude*weight;
                int off=checked((int)(s.Start+(long)i*s.Stride+s.PositionOffset+step));
                var dst=output.AsSpan(off,step);
                if(step==2)BinaryPrimitives.WriteUInt16LittleEndian(dst,BitConverter.HalfToUInt16Bits((Half)y));
                else BinaryPrimitives.WriteSingleLittleEndian(dst,y);
                int diff=0;for(int j=0;j<step;j++)if(dst[j]!=original[off+j])diff++;
                if(diff>0){changed++;changedBytes+=diff;}
            }
        }
        if(changed==0)throw new ArgumentException("No vertices changed");
        int actual=0;foreach(var s in targets){
            var rest=MeshGeometry.DecodePositions(original,s.Start,s.Stride,s.PositionOffset,s.Count,s.Type);
            var relevant=rest.Where((p,i)=>s.Mask==null||s.Mask[i]).ToArray();
            if(relevant.Length==0)throw new ArgumentException("Empty vertex mask during audit");
            float low=relevant.Min(p=>p.Y),high=relevant.Max(p=>p.Y);
            int step=s.Type==14?2:4;
            for(int i=0;i<s.Count;i++){
                if((s.Mask!=null&&!s.Mask[i])||MeshClassification.Weight(rest[i].Y,low,high,anchor)==0)continue;
                int off=checked((int)(s.Start+(long)i*s.Stride+s.PositionOffset+step));
                for(int j=0;j<step;j++)if(output[off+j]!=original[off+j])actual++;
            }
        }
        int total=0;for(int i=0;i<original.Length;i++)if(output[i]!=original[i])total++;
        if(actual!=total||total!=changedBytes)throw new InvalidOperationException("Protected byte audit failed");
        return(output,changed,changedBytes);
    }
}
