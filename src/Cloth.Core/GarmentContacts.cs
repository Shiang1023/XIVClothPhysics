using System.Numerics;
namespace XIVClothPhysics;

// Discrete point contacts, not continuous triangle collision.
public sealed class GarmentContacts {
    readonly HashSet<(int,int)> adjacent;
    readonly Dictionary<(int,int,int),List<int>> cells=new();
    readonly List<List<int>> pool=new();
    public const int MaxSelfNodes=4000;
    public GarmentContacts(IEnumerable<(int,int)> edges){adjacent=new(edges.Select(e=>(Math.Min(e.Item1,e.Item2),Math.Max(e.Item1,e.Item2))));}
    static (int,int,int) Cell(Vector3 p,float d)=>((int)MathF.Floor(p.X/d),(int)MathF.Floor(p.Y/d),(int)MathF.Floor(p.Z/d));
    // 0.5.32: candidate pairs are gathered once per solver step (radius
    // gap+margin) and only those are projected each iteration, instead of
    // rebuilding a 4 mm hash and probing 27 cells per node every iteration.
    readonly List<(int A,int B)> selfPairs=new();
    public int SelfPairs=>selfPairs.Count;
    public bool SelfPairBudgetHit {get;private set;}
    public const int MaxSelfPairs=200000;
    public void SelfDetect(Vector3[] p,Vector3[] rest,float[] w,float gap,float margin){
        if(p.Length>MaxSelfNodes||p.Length!=rest.Length||p.Length!=w.Length)throw new ArgumentException("Invalid self-contact node count");
        if(!float.IsFinite(gap)||gap<.001f||gap>.012f||!float.IsFinite(margin)||margin<0||margin>.05f)throw new ArgumentException("Invalid self-contact distance");
        selfPairs.Clear();SelfPairBudgetHit=false;
        float cell=gap+margin,r2=cell*cell,restMin=gap*gap*2.25f;
        foreach(var list in cells.Values){list.Clear();pool.Add(list);}cells.Clear();
        for(int i=0;i<p.Length;i++){
            if(!float.IsFinite(p[i].LengthSquared())||p[i].LengthSquared()>40000)throw new InvalidOperationException("Invalid contact position");
            var key=Cell(p[i],cell);
            if(!cells.TryGetValue(key,out var list)){
                if(pool.Count>0){list=pool[^1];pool.RemoveAt(pool.Count-1);}else list=new();
                cells.Add(key,list);
            }
            list.Add(i);
        }
        for(int i=0;i<p.Length;i++){
            var (x,y,z)=Cell(p[i],cell);
            for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)for(int dz=-1;dz<=1;dz++){
                if(!cells.TryGetValue((x+dx,y+dy,z+dz),out var list))continue;
                foreach(int j in list){
                    if(j<=i||w[i]+w[j]<=0||Vector3.DistanceSquared(p[i],p[j])>=r2)continue;
                    if(Vector3.DistanceSquared(rest[i],rest[j])<restMin||adjacent.Contains((i,j)))continue;
                    if(selfPairs.Count>=MaxSelfPairs){SelfPairBudgetHit=true;return;}
                    selfPairs.Add((i,j));
                }
            }
        }
    }
    public int SelfProjectCached(Vector3[] p,Vector3[] rest,float[] w,float gap){
        int hits=0;float d2min=gap*gap;
        foreach(var (i,j) in selfPairs){
            var v=p[i]-p[j];float d2=v.LengthSquared();if(d2>=d2min)continue;
            float mass=w[i]+w[j];float d=MathF.Sqrt(d2);
            var n=d>1e-7f?v/d:Vector3.Normalize(rest[i]-rest[j]);
            var correction=n*((gap-d)/mass);p[i]+=w[i]*correction;p[j]-=w[j]*correction;hits++;
        }
        return hits;
    }
    public int SelfProject(Vector3[] p,Vector3[] rest,float[] w,float gap){
        if(p.Length>MaxSelfNodes||p.Length!=rest.Length||p.Length!=w.Length)throw new ArgumentException("Invalid self-contact node count");
        if(!float.IsFinite(gap)||gap<.001f||gap>.012f)throw new ArgumentException("Invalid self-contact distance");
        foreach(var list in cells.Values){list.Clear();pool.Add(list);}cells.Clear();
        for(int i=0;i<p.Length;i++){
            if(!float.IsFinite(p[i].LengthSquared())||p[i].LengthSquared()>40000)throw new InvalidOperationException("Invalid contact position");
            var key=Cell(p[i],gap);
            if(!cells.TryGetValue(key,out var list)){
                if(pool.Count>0){list=pool[^1];pool.RemoveAt(pool.Count-1);}else list=new();
                cells.Add(key,list);
            }
            list.Add(i);
        }
        int hits=0,checks=0;float d2min=gap*gap;
        for(int i=0;i<p.Length;i++){
            var (x,y,z)=Cell(p[i],gap);
            for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)for(int dz=-1;dz<=1;dz++){
                if(!cells.TryGetValue((x+dx,y+dy,z+dz),out var list))continue;
                foreach(int j in list){
                    if(j<=i)continue;
                    if(++checks>500000)throw new InvalidOperationException("Self-contact candidate budget exceeded");
                    float mass=w[i]+w[j];if(mass<=0||adjacent.Contains((i,j))||Vector3.DistanceSquared(rest[i],rest[j])<d2min*2.25f)continue;
                    var v=p[i]-p[j];float d2=v.LengthSquared();if(d2>=d2min)continue;
                    float d=MathF.Sqrt(d2);
                    var n=d>1e-7f?v/d:Vector3.Normalize(rest[i]-rest[j]);
                    var correction=n*((gap-d)/mass);p[i]+=w[i]*correction;p[j]-=w[j]*correction;hits++;
                }
            }
        }
        return hits;
    }
    public static float Penetration(Vector3 p,BodyCapsule c,float gap){
        var axis=c.B-c.A;float len=axis.LengthSquared();
        var center=c.A+(len>1e-10f?Math.Clamp(Vector3.Dot(p-c.A,axis)/len,0,1):0)*axis;
        return Math.Max(0,c.Radius+gap-Vector3.Distance(p,center));
    }
    public static Vector3 Friction(Vector3 v,Vector3 n,float coefficient){
        if(n.LengthSquared()<1e-12f)return v;
        n=Vector3.Normalize(n);float normal=Vector3.Dot(v,n);
        return n*Math.Max(0,normal)+(v-n*normal)*(1-Math.Clamp(coefficient,0,1));
    }
}
