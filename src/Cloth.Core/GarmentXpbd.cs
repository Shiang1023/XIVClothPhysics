using System.Numerics;
namespace XIVClothPhysics;

// Independent CPU preview of an indexed garment. No game resource writes.
// Exact-position seam welding is optional; coincident independent layers can merge.
public sealed class GarmentXpbd {
    public const int MaxNodes=12000,MaxFaces=24000;
    public readonly Vector3[] Rest,P,V,Prev;
    public readonly float[] W;
    public readonly int[] VertexToNode;
    readonly List<Cloth.Constraint> stretch=new(),bend=new();
    readonly List<GarmentHinge> hinges=new();
    readonly List<GarmentArea> areas=new();
    readonly GarmentAdaptiveState adaptiveState=new();
    readonly GarmentMetricCoordinator metricCoordinator;
    public GarmentAdaptiveState AdaptiveState=>adaptiveState;
    public GarmentMetricCoordinator.Evidence MetricEvidence=>metricCoordinator.Last;
    public int AreaCount=>areas.Count;
    public int AreaBelow {get;private set;}
    public int AreaAbove {get;private set;}
    public int AreaInvalid {get;private set;}
    public float AreaMinRatio {get;private set;}=1;
    public float AreaMaxRatio {get;private set;}=1;
    public int ReinforcedHinges {get;private set;}
    public int HingeCount=>hinges.Count;
    public int HingeSkipped {get;private set;}
    public float HingeRmsError {get;private set;}
    public float HingeMaxError {get;private set;}
    readonly GarmentContacts contacts;
    readonly GarmentSideContacts sideContacts=new();
    readonly GarmentCcd ccd;
    public GarmentCcd Ccd=>ccd;
    public GarmentSideContacts SideContacts=>sideContacts;
    readonly (int,int,int)[] surfaceFaces;
    readonly GarmentAerodynamics aerodynamics;
    readonly GarmentAirInput airInput;
    public GarmentAirInput AirInput=>airInput;
    public float HemRestRadius {get;private set;}
    public float HemTargetRadius {get;private set;}
    public float HemSolvedRadius {get;private set;}
    readonly Vector3[] airVelocity,airAcceleration;
    public GarmentAerodynamics.Evidence AirEvidence=>aerodynamics.Last;
    public float FrameVerticalSpeed {get;private set;}
    public float HemMeanVerticalOffset {get;private set;}
    readonly bool[] reliefEligible;
    public int ReliefEligibleCount=>reliefEligible.Count(x=>x);
    public int RelievedPins {get;private set;}
    public float MaxPinRelief {get;private set;}
    public int ResidualPinnedOverlap {get;private set;}
    public float MaxPinnedPenetration {get;private set;}
    public bool IsReliefEligible(int renderVertex)=>reliefEligible[VertexToNode[renderVertex]];
    static float PinDepth(Vector3 point,IReadOnlyList<BodyCapsule> caps,float gap){
        float depth=0;foreach(var cap in caps)depth=Math.Max(depth,GarmentContacts.Penetration(point,cap,gap));return depth;
    }
    static Vector3 RelievePin(Vector3 target,IReadOnlyList<BodyCapsule> caps,float gap,float limit){
        // Search bounded candidates; never accept a position with worse maximum
        // proxy overlap. No claim of globally correct side or surface clearance.
        var best=target;float bestDepth=PinDepth(best,caps,gap);
        for(int it=0;it<4&&bestDepth>1e-5f;it++){
            var start=best;
            foreach(var cap in caps){
                var projected=cap.Project(start,gap,out bool hit);if(!hit)continue;
                var candidate=target+GarmentStability.Limit(projected-target,limit);
                float depth=PinDepth(candidate,caps,gap);
                if(depth+1e-6f<bestDepth){best=candidate;bestDepth=depth;}
            }
            if(best==start)break;
        }
        return best;
    }
    public int SurfaceFaceCount=>surfaceFaces.Length;
    public int SurfaceProjections {get;private set;}
    public GarmentSurfaceContacts.Evidence? SurfaceResidual {get;private set;}
    readonly (int A,int B,float Length)[] diagnosticEdges;
    public readonly float[] AnchorDistance;
    public float HemRmsOffset {get;private set;}
    public float HemMaxOffset {get;private set;}
    public float HemRmsSpeed {get;private set;}
    public int HemCount {get;private set;}
    // Multi-source shortest path on the original, welded triangle graph.
    // Normalize within each connected component; no frame-by-frame mask changes.
    static float[] BuildAnchorDistance(int count,float[] w,(int A,int B,float Length)[] edges,int[] components){
        var graph=Enumerable.Range(0,count).Select(_=>new List<(int,float)>()).ToArray();
        foreach(var e in edges){graph[e.A].Add((e.B,e.Length));graph[e.B].Add((e.A,e.Length));}
        var dist=Enumerable.Repeat(float.PositiveInfinity,count).ToArray();
        var q=new PriorityQueue<int,float>();
        for(int i=0;i<count;i++)if(w[i]==0){dist[i]=0;q.Enqueue(i,0);}
        while(q.TryDequeue(out int i,out float d)){
            if(d>dist[i])continue;
            foreach(var (j,len) in graph[i]){float n=d+len;if(n<dist[j]){dist[j]=n;q.Enqueue(j,n);}}
        }
        var max=new Dictionary<int,float>();
        for(int i=0;i<count;i++)if(float.IsFinite(dist[i]))max[components[i]]=Math.Max(max.GetValueOrDefault(components[i]),dist[i]);
        for(int i=0;i<count;i++){
            if(w[i]==0){dist[i]=0;continue;}
            if(!float.IsFinite(dist[i])||!max.TryGetValue(components[i],out float m)||m<=0)throw new ArgumentException("Movable particle has no anchor path");
            dist[i]=Math.Clamp(dist[i]/m,0,1);
        }
        return dist;
    }
    public readonly record struct PoseEvidence(float MinEdgeRatio,float MaxEdgeRatio,int ShortEdges,int Edges,int MovableOverlap,int PinnedOverlap,float MovableDepth,float PinnedDepth);
    public PoseEvidence InspectPose(Vector3[] targets,IReadOnlyList<BodyCapsule> capsules,float gap){
        ValidateTargets(targets);float min=float.PositiveInfinity,max=0,md=0,pd=0;int shortEdges=0,m=0,p=0;
        foreach(var edge in diagnosticEdges){float ratio=Vector3.Distance(targets[edge.A],targets[edge.B])/edge.Length;min=Math.Min(min,ratio);max=Math.Max(max,ratio);if(ratio<.25f)shortEdges++;}
        for(int i=0;i<targets.Length;i++){
            float depth=0;foreach(var c in capsules)depth=Math.Max(depth,GarmentContacts.Penetration(targets[i],c,gap));
            if(W[i]>0){md=Math.Max(md,depth);if(depth>1e-5f)m++;}else{pd=Math.Max(pd,depth);if(depth>1e-5f)p++;}
        }
        return new(float.IsFinite(min)?min:0,max,shortEdges,diagnosticEdges.Length,m,p,md,pd);
    }
    readonly Vector3[] contactNormals;
    readonly float[] contactWeight,requestedWeight,spreadWeight;
    public int SuppressedNodes {get;private set;}
    public float MinimumContactWeight {get;private set;}=1;
    public float ContactWeightAt(int renderVertex)=>contactWeight[VertexToNode[renderVertex]];
    void UpdateContactWeights(float dt,ClothSettings settings,Vector3 o,Quaternion q,IReadOnlyList<BodyCapsule>? capsules,Vector3[]? targets,GarmentAnimationGuide? guide,BodySurface? body=null){
        SuppressedNodes=0;MinimumContactWeight=1;
        if(guide==null||!guide.ContactAware||targets==null||!settings.Body||(capsules==null||capsules.Count==0)&&body==null){
            Array.Fill(contactWeight,1f);return;
        }
        Array.Fill(requestedWeight,1f);
        for(int i=0;i<P.Length;i++)if(W[i]>0){
            float depth=0;var target=Cloth.World(targets[i],o,q);
            if(throughLeg.Length==P.Length&&throughLeg[i])depth=Math.Max(depth,.05f);
            if(capsules!=null)foreach(var c in capsules)depth=Math.Max(depth,GarmentContacts.Penetration(target,c,settings.Gap));
            // 0.5.32: also stop pulling toward targets that sink into the actual
            // skin (beyond the bind-pose overlap), so guide and skin do not fight.
            if(body!=null&&body.Query(target,DeepTargetRadius,out _,out float sd)){
                float need=Math.Min(settings.Gap,body.RestOverlap!=null&&body.RestOverlap.Length==P.Length?body.RestOverlap[i]:settings.Gap);
                depth=Math.Max(depth,need-sd);
            }
            requestedWeight[i]=guide.ContactWeight(depth);
        }
        // One-ring propagation, using an immutable first pass so traversal order
        // cannot extend the suppression beyond immediate neighbors.
        Array.Copy(requestedWeight,spreadWeight,P.Length);
        foreach(var e in diagnosticEdges){
            if(W[e.A]>0&&W[e.B]>0){
                spreadWeight[e.A]=Math.Min(spreadWeight[e.A],.5f+.5f*requestedWeight[e.B]);
                spreadWeight[e.B]=Math.Min(spreadWeight[e.B],.5f+.5f*requestedWeight[e.A]);
            }
        }
        for(int i=0;i<P.Length;i++){
            contactWeight[i]=W[i]==0?1:guide.RecoverContactWeight(contactWeight[i],spreadWeight[i],dt);
            if(contactWeight[i]<.99f)SuppressedNodes++;
            MinimumContactWeight=Math.Min(MinimumContactWeight,contactWeight[i]);
        }
    }
    Vector3[]? previousTargets;
    public float MaxAnimatedEdgeRatio {get;private set;}=1;
    public float MaxGuideError {get;private set;}
    public int BodyContacts {get;private set;}
    // Stability options (off by default; the plugin turns them on).
    // SoftLimits: a teleporting target (pose switch, Brio jump) moves the free
    // cloth with it instead of stretching it, and the displacement/stretch
    // guards recover in place instead of throwing.
    public bool SoftLimits {get;set;}
    public float JumpThreshold {get;set;}=.05f;
    // Outward speed a collision push may leave in the velocity (m/s); <=0 off.
    public float MaxDepenetrationSpeed {get;set;}
    public int TargetJumps {get;private set;}
    public int SoftRecoveries {get;private set;}
    public float LastTargetJump {get;private set;}
    public GarmentFeel? Feel {get;set;}
    public bool PinsFromOverride {get;private set;}
    // Self-contact pairs gathered once per step (plugin turns this on).
    public bool CachedSelfContacts {get;set;}
    public bool SkinAwareGuide {get;set;}
    // 0.5.57: how deep below the skin a sunk guide target is still noticed (was
    // fixed 4.5 cm; thick Bibo+ thighs hide targets deeper than that, and the
    // guide then pulled the hem straight into the leg).
    public float DeepTargetRadius {get;set;}=.045f;
    // 0.5.59: skin-sized leg segments (solver space). A guide target that lies
    // beyond a leg (the straight path to it runs through the leg's core) is
    // treated like a sunk target: the guide stops pulling the cloth through.
    public IReadOnlyList<BodyCapsule>? ThroughLegCapsules {get;set;}
    public int ThroughLegTargets {get;private set;}
    public int UntrapHeldBack {get;private set;}
    bool[] throughLeg=[];float[] untrapWeight=[];
    // 0.5.60: computed every step, independent of the contact-aware guide, and
    // also used to keep "untrap" from walking a buried particle straight
    // through the leg to a target on the far side (the 0.5.59 miss).
    float[] UntrapWeights(){
        UntrapHeldBack=0;
        if(throughLeg.Length!=P.Length)return W;
        if(untrapWeight.Length!=P.Length)untrapWeight=new float[P.Length];
        for(int i=0;i<P.Length;i++){untrapWeight[i]=throughLeg[i]?0:W[i];if(throughLeg[i]&&W[i]>0)UntrapHeldBack++;}
        return untrapWeight;
    }
    void MarkThroughLeg(Vector3[]? targets,Vector3 o,Quaternion q){
        ThroughLegTargets=0;
        if(ThroughLegCapsules==null||targets==null){if(throughLeg.Length>0)Array.Clear(throughLeg);return;}
        if(throughLeg.Length!=P.Length)throughLeg=new bool[P.Length];
        for(int i=0;i<P.Length;i++){
            throughLeg[i]=false;if(W[i]==0)continue;
            var target=Cloth.World(targets[i],o,q);
            foreach(var leg in ThroughLegCapsules)
                if(GarmentLegSides.SegmentDistance(P[i],target,leg)<leg.Radius*.6f&&Vector3.DistanceSquared(P[i],target)>leg.Radius*leg.Radius*.25f){throughLeg[i]=true;ThroughLegTargets++;break;}
        }
    }
    public int SelfPairs=>contacts.SelfPairs;
    public float Inverted {get;private set;}
    public int TetherClamps {get;private set;}
    int[] tetherSource=[];float[] tetherLength=[];float[] hingeWeight=[];
    public int BodySurfaceContacts {get;private set;}
    // 0.5.62: solid skin, applied after the skin surface each iteration.
    public BodySdf? Sdf {get;set;}
    public float[]? SdfTolerance {get;set;}
    public float SdfLimit {get;set;}=.02f;
    public int SdfContacts {get;private set;}
    public float SdfFriction {get;set;}
    public bool SdfKeepSides {get;set;}=true;
    public bool SdfFaces {get;set;}=true;
    public float? GroundY {get;set;}
    public float GroundFriction {get;set;}=.5f;
    // 0.5.75: gravity direction in solver space. Normally straight down; a
    // Brio model rotation (an actor laid down by tilting the whole model)
    // turns the real "down" relative to the model, so the plugin passes it.
    // GroundY is then the floor offset along -Down (the up axis).
    Vector3 down=-Vector3.UnitY;
    public Vector3 Down {get=>down;set{float l=value.Length();down=float.IsFinite(l)&&l>.5f?value/l:-Vector3.UnitY;}}
    public int GroundContacts {get;private set;}
    public int BodySurfaceResidual {get;private set;}
    public float BodySurfaceDepth {get;private set;}
    Vector3[] bodyTargets=[];
    public int SelfContacts {get;private set;}
    public float MaxBodyPenetration {get;private set;}
    Vector3 frameOrigin;
    Quaternion frameRotation=Quaternion.Identity;
    public int StretchCount=>stretch.Count;
    public int BendCount=>bend.Count;
    public int PinnedCount=>W.Count(w=>w==0);
    public int OrphanComponents {get;}
    public int Components {get;private set;}
    public float MaxDisplacement {get;private set;}
    public float MaxStretchRatio {get;private set;}
    static bool Finite(Vector3 p)=>float.IsFinite(p.X)&&float.IsFinite(p.Y)&&float.IsFinite(p.Z);
    static (int,int) Key(int a,int b)=>(Math.Min(a,b),Math.Max(a,b));
    // pinOverride (per vertex, optional): true = hard pin. Replaces the height
    // band, e.g. pins chosen from skin weights (vertices the skirt bones cannot move).
    public GarmentXpbd(Vector3[] points,int[] indices,bool[] movable,float anchorFraction,bool weld=true,bool[]? pinOverride=null){
        if(points.Length<3||points.Length>MaxNodes||indices.Length<3||indices.Length%3!=0||indices.Length/3>MaxFaces||
           points.Length!=movable.Length||points.Any(p=>!Finite(p)||p.LengthSquared()>10000)||
           indices.Any(i=>i<0||i>=points.Length)||!float.IsFinite(anchorFraction)||anchorFraction<0||anchorFraction>.95f||
           !movable.Any(x=>x))throw new ArgumentException("Unsupported garment or empty mask");
        VertexToNode=new int[points.Length];var rest=new List<Vector3>();var allowed=new List<bool>();var map=new Dictionary<Vector3,int>();
        for(int i=0;i<points.Length;i++){
            if(weld&&map.TryGetValue(points[i],out int existing)){VertexToNode[i]=existing;allowed[existing]&=movable[i];}
            else{int id=rest.Count;VertexToNode[i]=id;rest.Add(points[i]);allowed.Add(movable[i]);if(weld)map.Add(points[i],id);}
        }
        Rest=rest.ToArray();P=new Vector3[Rest.Length];V=new Vector3[Rest.Length];Prev=new Vector3[Rest.Length];W=new float[Rest.Length];
        var lo=points.Where((p,i)=>movable[i]).Min(p=>p.Y);var hi=points.Where((p,i)=>movable[i]).Max(p=>p.Y);
        if(hi-lo<.0001f)throw new ArgumentException("Selected garment has no vertical extent");
        if(pinOverride!=null){
            if(pinOverride.Length!=points.Length)throw new ArgumentException("Pin override count mismatch");
            var pinNode=new bool[Rest.Length];
            for(int i=0;i<points.Length;i++)if(pinOverride[i])pinNode[VertexToNode[i]]=true;
            for(int i=0;i<Rest.Length;i++)W[i]=allowed[i]&&!pinNode[i]?1:0;
            PinsFromOverride=true;
        }else for(int i=0;i<Rest.Length;i++)W[i]=allowed[i]&&MeshClassification.Weight(Rest[i].Y,lo,hi,anchorFraction)>0?1:0;
        var opposite=new Dictionary<(int,int),List<int>>();
        var faces=new HashSet<(int,int,int)>();
        var parent=Enumerable.Range(0,Rest.Length).ToArray();var used=new bool[Rest.Length];
        int Find(int a){while(parent[a]!=a){parent[a]=parent[parent[a]];a=parent[a];}return a;}
        void Union(int a,int b){a=Find(a);b=Find(b);if(a!=b)parent[Math.Max(a,b)]=Math.Min(a,b);}
        void AddEdge(int a,int b,int c){var k=Key(a,b);if(!opposite.TryGetValue(k,out var list))opposite[k]=list=new();list.Add(c);Union(a,b);}
        for(int i=0;i<indices.Length;i+=3){
            int a=VertexToNode[indices[i]],b=VertexToNode[indices[i+1]],c=VertexToNode[indices[i+2]];
            if(a==b||b==c||a==c||Vector3.Cross(Rest[b]-Rest[a],Rest[c]-Rest[a]).LengthSquared()<1e-16f)continue;
            int[] order=[a,b,c];Array.Sort(order);if(!faces.Add((order[0],order[1],order[2])))continue;
            used[a]=used[b]=used[c]=true;AddEdge(a,b,c);AddEdge(b,c,a);AddEdge(c,a,b);
        }
        if(faces.Count==0)throw new ArgumentException("No nondegenerate garment faces");
        for(int i=0;i<W.Length;i++)if(!used[i])W[i]=0;
        var anchored=new HashSet<int>();for(int i=0;i<W.Length;i++)if(used[i]&&W[i]==0)anchored.Add(Find(i));
        var orphan=new HashSet<int>();for(int i=0;i<W.Length;i++)if(used[i]&&W[i]>0&&!anchored.Contains(Find(i))){orphan.Add(Find(i));W[i]=0;}
        OrphanComponents=orphan.Count;Components=Enumerable.Range(0,W.Length).Where(i=>used[i]).Select(Find).Distinct().Count();
        reliefEligible=new bool[W.Length];
        // Only the lower half of the original height-based anchor band, and
        // only explicitly allowed, referenced cloth. Mask boundaries, unused
        // vertices, unanchored components and the top half remain hard pins.
        for(int i=0;i<W.Length;i++){
            float depth=(hi-Rest[i].Y)/(hi-lo);
            reliefEligible[i]=W[i]==0&&allowed[i]&&used[i]&&!orphan.Contains(Find(i))&&
                anchorFraction>0&&depth>anchorFraction*.5f&&depth<=anchorFraction&&
                MeshClassification.Weight(Rest[i].Y,lo,hi,anchorFraction)==0;
        }
        if(!W.Any(w=>w>0))throw new ArgumentException("No movable anchored garment particles; review mask/anchors");
        var bends=new HashSet<(int,int)>();
        void Add(List<Cloth.Constraint> list,int a,int b){
            if(W[a]+W[b]==0)return;float len=Vector3.Distance(Rest[a],Rest[b]);if(len>1e-6f)list.Add(new(a,b,len));
        }
        foreach(var pair in opposite){
            Add(stretch,pair.Key.Item1,pair.Key.Item2);
            // Opposite-vertex distance is an approximate bend constraint, not a dihedral-angle solver.
            var side=pair.Value;
            if(side.Count!=2||side[0]==side[1])continue;
            int a=pair.Key.Item1,b=pair.Key.Item2,c=side[0],d=side[1];
            if(W[a]+W[b]+W[c]+W[d]>0&&GarmentHinge.Evaluate(Rest[a],Rest[b],Rest[c],Rest[d],out float angle,out _,out _,out _,out _))
                hinges.Add(new(a,b,c,d,angle));
            var k=Key(side[0],side[1]);
            if(!opposite.ContainsKey(k)&&bends.Add(k))Add(bend,k.Item1,k.Item2);
        }
        surfaceFaces=faces.OrderBy(f=>f.Item1).ThenBy(f=>f.Item2).ThenBy(f=>f.Item3).ToArray();
        foreach(var (a,b,c) in surfaceFaces){
            if(W[a]+W[b]+W[c]<=0)continue;
            float area=GarmentArea.Measure(Rest[a],Rest[b],Rest[c]);
            if(float.IsFinite(area)&&area>=1e-8f)areas.Add(new(a,b,c,area));
        }
        var metricEdges=new Dictionary<(int,int),int>();
        for(int i=0;i<stretch.Count;i++)metricEdges[Key(stretch[i].A,stretch[i].B)]=i;
        var metricFaces=new List<GarmentMetricCoordinator.Face>();
        foreach(var face in areas)if(W[face.A]>0&&W[face.B]>0&&W[face.C]>0&&
            metricEdges.TryGetValue(Key(face.A,face.B),out int ab)&&
            metricEdges.TryGetValue(Key(face.B,face.C),out int bc)&&
            metricEdges.TryGetValue(Key(face.C,face.A),out int ca))
            metricFaces.Add(new(ab,bc,ca,face.RestArea));
        metricCoordinator=new(stretch.Select(c=>c.L).ToArray(),metricFaces.ToArray());
        airInput=new GarmentAirInput(P.Length);aerodynamics=new GarmentAerodynamics(Rest,surfaceFaces);airVelocity=new Vector3[P.Length];airAcceleration=new Vector3[P.Length];
        diagnosticEdges=opposite.Keys.Select(e=>(A:e.Item1,B:e.Item2,Length:Vector3.Distance(Rest[e.Item1],Rest[e.Item2]))).Where(e=>e.Length>1e-6f).ToArray();
        AnchorDistance=BuildAnchorDistance(Rest.Length,W,diagnosticEdges,Enumerable.Range(0,Rest.Length).Select(Find).ToArray());
        HemCount=Enumerable.Range(0,W.Length).Count(i=>W[i]>0&&AnchorDistance[i]>=.75f);
        HemRestRadius=HemRadius(Rest,Vector3.UnitY);
        ccd=new GarmentCcd(P.Length);
        contacts=new GarmentContacts(opposite.Keys.Concat(bends));contactNormals=new Vector3[P.Length];
        contactWeight=new float[P.Length];requestedWeight=new float[P.Length];spreadWeight=new float[P.Length];
        BuildTethers(diagnosticEdges);
        hingeWeight=hinges.Select(h=>{
            float e2=Vector3.DistanceSquared(Rest[h.A],Rest[h.B]);
            float area=(Vector3.Cross(Rest[h.B]-Rest[h.A],Rest[h.C]-Rest[h.A]).Length()+Vector3.Cross(Rest[h.B]-Rest[h.A],Rest[h.D]-Rest[h.A]).Length())*.5f;
            return e2>1e-12f?Math.Clamp(area/e2/.866f,.1f,10f):1f;}).ToArray();
        Reset(Vector3.Zero,Quaternion.Identity);
    }
    // Nearest pin along the fabric and the path length to it (raw metres).
    void BuildTethers((int A,int B,float Length)[] edges){
        var graph=Enumerable.Range(0,Rest.Length).Select(_=>new List<(int,float)>()).ToArray();
        foreach(var e in edges){graph[e.A].Add((e.B,e.Length));graph[e.B].Add((e.A,e.Length));}
        tetherLength=Enumerable.Repeat(float.PositiveInfinity,Rest.Length).ToArray();tetherSource=Enumerable.Repeat(-1,Rest.Length).ToArray();
        var q=new PriorityQueue<int,float>();
        for(int i=0;i<Rest.Length;i++)if(W[i]==0){tetherLength[i]=0;tetherSource[i]=i;q.Enqueue(i,0);}
        while(q.TryDequeue(out int i,out float d)){
            if(d>tetherLength[i])continue;
            foreach(var (j,len) in graph[i]){float n=d+len;if(n<tetherLength[j]){tetherLength[j]=n;tetherSource[j]=tetherSource[i];q.Enqueue(j,n);}}
        }
    }
    // RMS spread about hem centroid, projected perpendicular to the pelvis up
    // axis. A spread proxy only, not circumference, volume or fold quality.
    float HemRadius(Vector3[] positions,Vector3 up){
        if(HemCount==0)return 0;
        Vector3 center=Vector3.Zero;
        for(int i=0;i<positions.Length;i++)if(W[i]>0&&AnchorDistance[i]>=.75f)center+=positions[i];
        center/=HemCount;float sum=0;
        for(int i=0;i<positions.Length;i++)if(W[i]>0&&AnchorDistance[i]>=.75f){
            var delta=positions[i]-center;delta-=up*Vector3.Dot(delta,up);sum+=delta.LengthSquared();
        }
        return MathF.Sqrt(sum/HemCount);
    }
    public void Reset(Vector3 o,Quaternion q,Vector3[]? targets=null){
        ValidateTargets(targets);adaptiveState.Reset();metricCoordinator.Clear();ccd.Clear();sideContacts.Clear();aerodynamics.Clear();airInput.Reset();FrameVerticalSpeed=HemMeanVerticalOffset=0;
        HemTargetRadius=HemSolvedRadius=HemRadius(targets??Rest,Vector3.UnitY);
        frameOrigin=o;frameRotation=q;previousTargets=targets==null?null:(Vector3[])targets.Clone();
        HingeSkipped=0;HingeRmsError=HingeMaxError=0;
        AreaBelow=AreaAbove=AreaInvalid=ReinforcedHinges=0;AreaMinRatio=AreaMaxRatio=1;
        MaxAnimatedEdgeRatio=1;MaxGuideError=0;HemRmsOffset=HemMaxOffset=HemRmsSpeed=0;
        Array.Fill(contactWeight,1f);SuppressedNodes=0;MinimumContactWeight=1;
        for(int i=0;i<P.Length;i++){P[i]=Prev[i]=Cloth.World(targets?[i]??Rest[i],o,q);V[i]=Vector3.Zero;}
        MaxDisplacement=0;MaxStretchRatio=1;BodyContacts=SelfContacts=0;MaxBodyPenetration=0;SurfaceProjections=0;SurfaceResidual=null;
        RelievedPins=ResidualPinnedOverlap=0;MaxPinRelief=MaxPinnedPenetration=0;
    }
    void ValidateTargets(Vector3[]? targets){if(targets!=null&&(targets.Length!=Rest.Length||targets.Any(p=>!Finite(p)||p.LengthSquared()>10000)))throw new ArgumentException("Invalid skin targets");}
    void Solve(Cloth.Constraint c,float alpha,float length,float compressionAlpha=-1){
        float wa=W[c.A],wb=W[c.B];var delta=P[c.A]-P[c.B];float d=delta.Length();if(d<1e-9f)return;
        if(compressionAlpha>=0&&d<length)alpha=compressionAlpha;
        float dl=(-(d-length)-alpha*c.Lambda)/(wa+wb+alpha);c.Lambda+=dl;var correction=delta*(dl/d);
        P[c.A]+=wa*correction;P[c.B]-=wb*correction;
    }
    public void Step(float dt,ClothSettings s,Vector3 o,Quaternion q,IReadOnlyList<BodyCapsule>? capsules=null,float friction=.15f,float selfGap=.004f,GarmentStability? stability=null,Vector3[]? targets=null,GarmentAnimationGuide? guide=null,bool surfaceContact=false,float surfaceLimit=.02f,bool pinRelief=false,float pinReliefLimit=.015f,bool sideRecovery=false,float sideLimit=.02f,GarmentAirSettings? air=null,bool angularBend=false,float angularAnimation=0,GarmentShapeSettings? shape=null,GarmentAdaptiveSettings? adaptive=null,bool continuousContact=false,BodySurface? bodySurface=null,float bodyBand=.03f,float bodyLimit=.02f){
        ValidateTargets(targets);
        if(!float.IsFinite(dt)||dt<=0||dt>.05f||!Finite(o)||!float.IsFinite(q.LengthSquared())||MathF.Abs(q.LengthSquared()-1)>.01f)throw new ArgumentException("Invalid frame");
        s.Sanitize();stability?.Sanitize();guide?.Sanitize();shape?.Sanitize();
        bool guided=guide!=null&&targets!=null;
        adaptive?.Sanitize();
        adaptiveState.Update((o-frameOrigin)/dt,MathF.Abs(Quaternion.Dot(q,frameRotation))<.9238795f,dt,guided?adaptive:null);
        metricCoordinator.Clear();
        var feel=Feel;feel?.Sanitize();
        Inverted=feel!=null&&feel.GravityAwareGuide?GarmentFeel.Inversion(q,-down):0;
        float Influence(int i)=>guided?guide!.Influence(AnchorDistance[i])*contactWeight[i]*adaptiveState.Influence(AnchorDistance[i])*
            (Inverted>0?1-Inverted*(1-feel!.InvertedHemFollow)*GarmentFeel.Smooth(.1f,.6f,AnchorDistance[i]):1):1;
        float Metric(Cloth.Constraint c,bool bending){float l=guide!.ReferenceLength(c.L,Vector3.Distance(targets![c.A],targets[c.B]),bending);return guide.Metric(l,c.L,(AnchorDistance[c.A]+AnchorDistance[c.B])*.5f,bending);}
        if(!float.IsFinite(friction)||friction<0||friction>1)throw new ArgumentException("Invalid friction");
        if(capsules!=null&&(capsules.Count>12||capsules.Any(c=>!Finite(c.A)||!Finite(c.B)||!float.IsFinite(c.Radius)||c.Radius<.005f||c.Radius>.3f)))throw new ArgumentException("Invalid collision capsule");
        if(s.Self&&P.Length>GarmentContacts.MaxSelfNodes)throw new ArgumentException("Self-contact node limit; disable self collision");
        bool surfaceActive=surfaceContact&&s.Body&&capsules!=null&&capsules.Count>0;
        if(surfaceActive&&(surfaceFaces.Length>GarmentSurfaceContacts.MaxFaces||!float.IsFinite(surfaceLimit)||surfaceLimit<.002f||surfaceLimit>.05f))throw new ArgumentException("Unsupported surface contact budget or correction limit");
        bool reliefActive=pinRelief&&targets!=null&&s.Body&&capsules!=null&&capsules.Count>0;
        if(reliefActive&&(!float.IsFinite(pinReliefLimit)||pinReliefLimit<.002f||pinReliefLimit>.04f))throw new ArgumentException("Invalid pin relief limit");
        bool ccdActive=continuousContact&&s.Body&&capsules!=null&&capsules.Count>0;
        if(ccdActive)ccd.Begin(P,capsules!,s.Gap,Vector3.Distance(o,frameOrigin)>.18f||MathF.Abs(Quaternion.Dot(q,frameRotation))<.9238795f);
        else ccd.Clear();
        bool meshActive=bodySurface!=null&&s.Body&&bodySurface.ActiveFaces>0;
        if(meshActive&&(!float.IsFinite(bodyBand)||bodyBand<.005f||bodyBand>.08f||!float.IsFinite(bodyLimit)||bodyLimit<.002f||bodyLimit>.05f))throw new ArgumentException("Invalid body surface band or correction limit");
        BodySurfaceContacts=BodySurfaceResidual=0;BodySurfaceDepth=0;SdfContacts=0;

        bool sideActive=sideRecovery&&s.Body&&capsules!=null&&capsules.Count>0;
        if(sideActive)sideContacts.Begin(P,W,capsules!,dt,s.Gap,sideLimit);else sideContacts.Clear();
        RelievedPins=ResidualPinnedOverlap=0;MaxPinRelief=MaxPinnedPenetration=0;
        SurfaceProjections=0;SurfaceResidual=null;
        MarkThroughLeg(targets,o,q);
        UpdateContactWeights(dt,s,o,q,capsules,targets,guide,meshActive&&SkinAwareGuide?bodySurface:null);
        BodyContacts=SelfContacts=0;MaxBodyPenetration=0;Array.Clear(contactNormals);
        var rootVelocity=(o-frameOrigin)/dt;
        FrameVerticalSpeed=rootVelocity.Y;
        aerodynamics.Clear();
        if(stability!=null)rootVelocity=GarmentStability.Limit(rootVelocity,stability.MaxLagSpeed);
        float carry=1-s.Inertia,damp=MathF.Exp(-s.Damping*dt);
        var dq=q*Quaternion.Conjugate(frameRotation);
        bool jump=false;
        if(SoftLimits&&targets!=null&&previousTargets!=null&&previousTargets.Length==P.Length){
            float maxJump=0;
            for(int i=0;i<P.Length;i++)maxJump=Math.Max(maxJump,Vector3.DistanceSquared(Cloth.World(targets[i],o,q),Cloth.World(previousTargets[i],frameOrigin,frameRotation)));
            LastTargetJump=MathF.Sqrt(maxJump);
            jump=float.IsFinite(JumpThreshold)&&JumpThreshold>0&&LastTargetJump>JumpThreshold;
            if(jump)TargetJumps++;
        }
        for(int i=0;i<P.Length;i++){
            if(jump&&W[i]>0){
                // Move with the animation; keep the cloth's offset from it.
                P[i]+=Cloth.World(targets![i],o,q)-Cloth.World(previousTargets![i],frameOrigin,frameRotation);
                Prev[i]=P[i];V[i]=Vector3.Zero;
                if(air!=null)airVelocity[i]=Vector3.Zero;
                continue;
            }
            if(W[i]==0){
                Prev[i]=P[i];var target=Cloth.World(targets?[i]??Rest[i],o,q);
                P[i]=reliefActive&&reliefEligible[i]?RelievePin(target,capsules!,s.Gap,pinReliefLimit):target;
                float offset=Vector3.Distance(P[i],target);
                if(offset>1e-6f){RelievedPins++;MaxPinRelief=Math.Max(MaxPinRelief,offset);}
                if(air!=null)airVelocity[i]=(P[i]-Prev[i])/dt;
                V[i]=Vector3.Zero;continue;
            }
            var preCarry=P[i];
            if(stability!=null){
                P[i]=stability.Carry(P[i],frameOrigin,o,dq,s.Inertia,dt);
                V[i]=Vector3.Transform(V[i],dq);
            }else if(carry>0){
                var carried=Vector3.Transform(P[i]-frameOrigin,dq)+o;
                P[i]=Vector3.Lerp(P[i],carried,carry);
                V[i]=Vector3.Lerp(V[i],Vector3.Transform(V[i],dq),carry);
            }
            if(guided&&previousTargets!=null)P[i]+=Vector3.Transform(guide!.CarryDelta(previousTargets[i],targets![i],Influence(i)),q);
            Prev[i]=P[i];V[i]*=damp;
            // V is reconstructed relative to post-carry Prev, so include actual
            // transported displacement exactly once to estimate world-axis flow.
            if(air!=null)airVelocity[i]=V[i]+(P[i]-preCarry)/dt;
        }
        if(air!=null){
            // A raw frame jump is not reliable evidence of ambient-relative
            // speed. Reject only for filtered air input, not for the solver.
            bool discontinuity=Vector3.Distance(o,frameOrigin)>12*dt||
                MathF.Abs(Quaternion.Dot(q,frameRotation))<.9238795f;
            airInput.Apply(airVelocity,air,dt,discontinuity);
            aerodynamics.Compute(P,airVelocity,W,air,airAcceleration);
        }else airInput.Reset();
        for(int i=0;i<P.Length;i++)if(W[i]>0){
            P[i]+=V[i]*dt;P[i]+=down*(s.Gravity*dt*dt);
            if(air!=null)P[i]+=airAcceleration[i]*(dt*dt);
            if(stability!=null)P[i]+=stability.Restore(P[i],Cloth.World(targets?[i]??Rest[i],o,q),q,dt)*Influence(i);
        }
        if(ccdActive){ccd.Detect(P,W,capsules!,s.Gap);ccd.Project(P,contactNormals);}
        if(meshActive){
            Vector3[]? targetWorld=null;
            if(targets!=null){
                if(bodyTargets.Length!=P.Length)bodyTargets=new Vector3[P.Length];
                for(int i=0;i<P.Length;i++)bodyTargets[i]=Cloth.World(targets[i],o,q);
                targetWorld=bodyTargets;
            }
            bodySurface!.Detect(P,W,bodyBand,targetWorld);
            if(targetWorld!=null&&bodySurface.Untrap(P,Prev,UntrapWeights(),targetWorld,bodyBand,.02f)>0)bodySurface.Detect(P,W,bodyBand,targetWorld);
        }
        if(s.Self&&CachedSelfContacts)contacts.SelfDetect(P,Rest,W,selfGap,.01f);
        frameOrigin=o;frameRotation=q;
        float aS=(1-s.Stretch)*.00000025f/(dt*dt),aB=(1-s.Bend)*.00002f/(dt*dt);
        bool remap=feel!=null&&feel.RemapBend;
        if(remap)aB=GarmentFeel.BendCompliance(s.Bend)/(dt*dt);
        float aC=feel!=null&&feel.CompressionSoft?Math.Max(aS,feel.CompressionCompliance/(dt*dt)):aS;
        bool tetherActive=feel!=null&&feel.Tether&&tetherSource.Length==P.Length;TetherClamps=0;
        bool useHinges=angularBend&&hinges.Count>0;
        angularAnimation=float.IsFinite(angularAnimation)?Math.Clamp(angularAnimation,0,1):0;
        // Separate angular compliance: not directly equivalent to legacy distance stiffness.
        float aH=remap?GarmentFeel.BendCompliance(s.Bend)*1000f/(dt*dt):(1-s.Bend)*.015f/(dt*dt);
        bool areaActive=shape!=null&&shape.AreaEnabled&&shape.AreaStiffness>0;
        float aArea=areaActive?(1-shape!.AreaStiffness)*.000002f/(dt*dt):0;
        AreaBelow=AreaAbove=AreaInvalid=ReinforcedHinges=0;AreaMinRatio=AreaMaxRatio=1;
        if(areaActive)foreach(var area in areas)area.Begin();
        if(useHinges&&s.Bend>0&&shape!=null&&shape.CreaseBoost>0)
            ReinforcedHinges=hinges.Count(h=>GarmentShapeSettings.CreaseWeight(h.RestAngle)>0);
        HingeSkipped=0;HingeRmsError=HingeMaxError=0;
        if(useHinges)foreach(var hinge in hinges){
            hinge.Lambda=0;hinge.Target=hinge.RestAngle;
            if(guided&&angularAnimation>0&&hinge.Measure(targets!,out float posed)){
                float distance=(AnchorDistance[hinge.A]+AnchorDistance[hinge.B]+AnchorDistance[hinge.C]+AnchorDistance[hinge.D])*.25f;
                float amount=angularAnimation*guide!.MetricRetention(distance,true);
                hinge.Target=GarmentHinge.Wrap(hinge.RestAngle+GarmentHinge.Wrap(posed-hinge.RestAngle)*amount);
            }
        }
        float[]? stretchLengths=null,bendLengths=null;
        if(guided){
            stretchLengths=stretch.Select(c=>Metric(c,false)).ToArray();
            if(feel!=null&&feel.RestLengthStretch)for(int j=0;j<stretch.Count;j++){
                // Away from the waist band the fabric does not shrink with the
                // skin (so it wrinkles), but where the skinning stretches it
                // over a leg the longer skinned length is kept: forcing the
                // real length there pulls the cloth taut through the thigh.
                float t=GarmentFeel.Smooth(.15f,.4f,(AnchorDistance[stretch[j].A]+AnchorDistance[stretch[j].B])*.5f);
                float target=Math.Max(stretch[j].L,stretchLengths[j]);
                stretchLengths[j]+=(target-stretchLengths[j])*t;
            }
            if(areaActive&&adaptive!=null&&adaptive.CoordinateMetrics)metricCoordinator.Apply(stretchLengths,shape!.MinAreaRatio,shape.MaxAreaRatio,adaptive.MetricStrength);
            if(!useHinges)bendLengths=bend.Select(c=>Metric(c,true)).ToArray();
        }
        if(Sdf!=null){Sdf.KeepSides=SdfKeepSides;Sdf.BeginStep(Prev,W);if(SdfFaces)Sdf.BeginFaces(Prev,W,surfaceFaces);}
        foreach(var c in stretch)c.Lambda=0;foreach(var c in bend)c.Lambda=0;
        for(int it=0;it<s.Iterations;it++){
            if(guided)for(int i=0;i<P.Length;i++)if(W[i]>0)
                P[i]+=guide!.Correction(P[i],Cloth.World(targets![i],o,q),dt,s.Iterations,Influence(i));
            for(int j=0;j<stretch.Count;j++)Solve(stretch[j],aS,stretchLengths?[j]??stretch[j].L,aC);
            if(tetherActive)for(int i=0;i<P.Length;i++){
                int src=tetherSource[i];if(W[i]==0||src<0||!float.IsFinite(tetherLength[i]))continue;
                float limit=tetherLength[i]*Feel!.TetherSlack;
                if(targets!=null)limit=Math.Max(limit,Vector3.Distance(targets[i],targets[src])*1.05f);
                var d=P[i]-P[src];float len=d.Length();
                if(len>limit&&len>1e-9f){P[i]=P[src]+d*(limit/len);TetherClamps++;}
            }
            if(areaActive)foreach(var area in areas)area.Solve(P,W,shape!.MinAreaRatio,shape.MaxAreaRatio,aArea,.003f);
            if(useHinges){int hingeIndex=0;if(s.Bend>0)foreach(var hinge in hinges){
                float alpha=shape==null?aH:aH/(1+shape.CreaseBoost*GarmentShapeSettings.CreaseWeight(hinge.RestAngle));
                if(remap)alpha*=hingeWeight[hingeIndex++];
                hinge.Solve(P,W,alpha,.005f);
            }}
            else for(int j=0;j<bend.Count;j++)Solve(bend[j],aB,bendLengths?[j]??bend[j].L);
            if(s.Self)SelfContacts+=CachedSelfContacts?contacts.SelfProjectCached(P,Rest,W,selfGap):contacts.SelfProject(P,Rest,W,selfGap);
            if(ccdActive)ccd.Project(P,contactNormals);
            if(surfaceActive)SurfaceProjections+=GarmentSurfaceContacts.Project(P,Prev,W,contactNormals,surfaceFaces,capsules!,s.Gap,surfaceLimit);
            if(s.Body&&capsules!=null)for(int i=0;i<P.Length;i++)if(W[i]>0)for(int j=0;j<capsules.Count;j++){
                var c=capsules[j];bool hit;
                var next=sideActive?sideContacts.Project(i,j,P[i],c,out hit):c.Project(P[i],s.Gap,out hit);
                if(hit){contactNormals[i]+=next-P[i];P[i]=next;BodyContacts++;}
            }
            // Actual skin last, so the visible surface wins over the capsule core.
            if(meshActive)BodySurfaceContacts+=bodySurface!.Project(P,W,contactNormals,s.Gap,bodyBand,bodyLimit);
            if(Sdf!=null&&s.Body){
                var tolerance=SdfTolerance!=null&&SdfTolerance.Length==P.Length?SdfTolerance:null;
                // 0.5.69: faces every third iteration and on the last one (cost).
                if(SdfFaces&&(it%3==0||it==s.Iterations-1))Sdf.ProjectFaces(P,W,surfaceFaces,contactNormals,s.Gap,SdfLimit*1.5f,tolerance);
                SdfContacts+=Sdf.Project(P,W,contactNormals,s.Gap,SdfLimit,tolerance);
            }
        }
        if(Sdf!=null&&s.Body&&SdfFriction>0)Sdf.Friction(P,Prev,W,SdfFriction);
        // 0.5.69: the ground (the actor's root height). Lying or kneeling on the
        // floor, a long skirt used to fall straight through it.
        if(GroundY is float ground){
            float floor=ground+s.Gap;GroundContacts=0;var up=-down;
            for(int i=0;i<P.Length;i++){
                float h=Vector3.Dot(P[i],up);
                if(W[i]==0||h>=floor)continue;
                P[i]+=up*(floor-h);
                var move=P[i]-Prev[i];var tangent=move-up*Vector3.Dot(move,up);
                P[i]-=tangent*GroundFriction;
                contactNormals[i]+=up*1e-4f;GroundContacts++;
            }
        }
        if(ccdActive)ccd.Inspect(P);
        if(meshActive)(BodySurfaceResidual,BodySurfaceDepth)=bodySurface!.Residual(P,W,bodyBand);
        if(sideActive)sideContacts.End(P,W,capsules!);
        if(surfaceActive)SurfaceResidual=GarmentSurfaceContacts.Inspect(P,W,surfaceFaces,capsules!,s.Gap);
        MaxDisplacement=0;MaxStretchRatio=1;HemMaxOffset=0;float hemSquared=0,hemSpeedSquared=0,hemY=0;
        for(int i=0;i<P.Length;i++){
            if(W[i]>0){V[i]=(P[i]-Prev[i])/dt;if(contactNormals[i].LengthSquared()>1e-12f)V[i]=GarmentContacts.Friction(V[i]-rootVelocity,contactNormals[i],friction)+rootVelocity;
                if(MaxDepenetrationSpeed>0&&contactNormals[i].LengthSquared()>1e-12f){
                    // A push-out is a position fix, not an impulse: keep at most
                    // MaxDepenetrationSpeed of it as outward velocity.
                    float push=contactNormals[i].Length();var n=contactNormals[i]/push;
                    float vn=Vector3.Dot(V[i],n),excess=push/dt-MaxDepenetrationSpeed;
                    if(vn>0&&excess>0)V[i]-=n*Math.Min(vn,excess);
                }
                float speed=V[i].Length();if(speed>3)V[i]*=3/speed;
                if(s.Body&&capsules!=null)foreach(var c in capsules)MaxBodyPenetration=Math.Max(MaxBodyPenetration,GarmentContacts.Penetration(P[i],c,s.Gap));}
            if(W[i]==0&&s.Body&&capsules!=null){float depth=PinDepth(P[i],capsules,s.Gap);if(depth>1e-5f)ResidualPinnedOverlap++;MaxPinnedPenetration=Math.Max(MaxPinnedPenetration,depth);}
            if(!Finite(P[i])||!Finite(V[i]))throw new InvalidOperationException("Nonfinite garment simulation");
            float error=Vector3.Distance(P[i],Cloth.World(targets?[i]??Rest[i],o,q));
            MaxDisplacement=Math.Max(MaxDisplacement,error);
            if(W[i]>0&&AnchorDistance[i]>=.75f){HemMaxOffset=Math.Max(HemMaxOffset,error);hemSquared+=error*error;hemSpeedSquared+=V[i].LengthSquared();hemY+=P[i].Y-Cloth.World(targets?[i]??Rest[i],o,q).Y;}
        }
        if(useHinges){float sum=0;int valid=0;
            foreach(var hinge in hinges){if(!hinge.Measure(P,out float angle)){HingeSkipped++;continue;}
                float error=MathF.Abs(GarmentHinge.Wrap(angle-hinge.Target));sum+=error*error;valid++;HingeMaxError=Math.Max(HingeMaxError,error);}
            HingeRmsError=valid>0?MathF.Sqrt(sum/valid):0;
        }
        if(shape!=null&&areas.Count>0){
            float min=float.PositiveInfinity,max=0;int valid=0;
            foreach(var area in areas){
                float ratio=area.Ratio(P);
                if(!float.IsFinite(ratio)){AreaInvalid++;continue;}
                min=Math.Min(min,ratio);max=Math.Max(max,ratio);valid++;
                if(ratio<shape.MinAreaRatio-.001f)AreaBelow++;
                if(ratio>shape.MaxAreaRatio+.001f)AreaAbove++;
                if(ratio<=1e-6f)AreaInvalid++;
            }
            AreaMinRatio=valid>0?min:0;AreaMaxRatio=valid>0?max:0;
        }
        HemMeanVerticalOffset=HemCount>0?hemY/HemCount:0;
        HemTargetRadius=HemRadius(targets??Rest,Vector3.UnitY);
        HemSolvedRadius=HemRadius(P,Vector3.Transform(Vector3.UnitY,q));
        HemRmsOffset=HemCount>0?MathF.Sqrt(hemSquared/HemCount):0;HemRmsSpeed=HemCount>0?MathF.Sqrt(hemSpeedSquared/HemCount):0;
        MaxAnimatedEdgeRatio=1;MaxGuideError=targets!=null?MaxDisplacement:0;
        foreach(var c in stretch){
            float len=Vector3.Distance(P[c.A],P[c.B]);
            MaxStretchRatio=Math.Max(MaxStretchRatio,len/c.L);
            if(targets!=null){
                float posed=Vector3.Distance(targets[c.A],targets[c.B]);
                if(posed>1e-6f)MaxAnimatedEdgeRatio=Math.Max(MaxAnimatedEdgeRatio,len/posed);
            }
        }
        previousTargets=targets==null?null:(Vector3[])targets.Clone();
        if(SoftLimits&&float.IsFinite(MaxDisplacement)&&float.IsFinite(MaxStretchRatio)&&(MaxDisplacement>.75f||MaxStretchRatio>8)){
            // Recover in place: torn or runaway cloth snaps to the animated
            // shape (stretch) or is pulled back within 0.6 m (displacement).
            bool torn=MaxStretchRatio>8;
            for(int i=0;i<P.Length;i++){
                if(W[i]==0)continue;
                var target=Cloth.World(targets?[i]??Rest[i],o,q);var offset=P[i]-target;float error=offset.Length();
                if(torn)P[i]=target;else if(error>.6f)P[i]=target+offset*(.6f/error);else continue;
                Prev[i]=P[i];V[i]=Vector3.Zero;
            }
            SoftRecoveries++;return;
        }
        if(MaxDisplacement>.75f||!float.IsFinite(MaxStretchRatio)||MaxStretchRatio>8)throw new InvalidOperationException("Garment stability limit reached");
    }
    public Vector3 LocalVertex(int index)=>Cloth.Local(P[VertexToNode[index]],frameOrigin,frameRotation);
    public bool IsPinned(int index)=>W[VertexToNode[index]]==0;
}
