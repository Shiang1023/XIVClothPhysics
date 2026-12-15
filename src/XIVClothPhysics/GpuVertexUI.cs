using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;

// P3 (0.5.46): the real skirt follows the physics by rewriting its GPU vertex
// buffer instead of moving the 12 skirt bones. Bind-space position =
// original + inverse(blended skin transform) * (physics - skinned), so the
// game's own skinning puts each vertex where the solver has it.
public sealed partial class Plugin {
    readonly object gpuLock=new();
    GpuVertexSwap? gpuSwap;
    LiftMesh? gpuMesh;
    byte[][] loadedLodVertexData=[];
    byte[]? gpuPending;
    string gpuStatus="",gpuVerifyStatus="",gpuFollowStatus="";
    float gpuFlare=.05f;
    bool gpuPulse,gpuFollow,gpuStartedInGpose,gpuDrawRegistered;
    uint gpuZone;
    int gpuFollowFrames;

    void RememberLodVertexData(Lumina.Data.Files.MdlFile file){
        try{
            var h=file.FileHeader;int n=Math.Min((int)h.LodCount,3);
            loadedLodVertexData=Enumerable.Range(0,n).Select(l=>file.Data.AsSpan(checked((int)h.VertexOffset[l]),checked((int)h.VertexBufferSize[l])).ToArray()).ToArray();
        }catch{loadedLodVertexData=[];}
    }
    void EnsureGpuDraw(){if(!gpuDrawRegistered){pi.UiBuilder.Draw+=GpuFrame;gpuDrawRegistered=true;}}
    // While a buffer is swapped, Dalamud must keep calling Draw (it is where the
    // upload happens) even when GPose or the user hides the UI.
    void ForceUiDraw(bool force){
        pi.UiBuilder.DisableGposeUiHide=force||config.ShowDuringGpose;
        pi.UiBuilder.DisableUserUiHide=force;
        pi.UiBuilder.DisableCutsceneUiHide=force;
    }
    bool HiddenByGame=>gpuSwap!=null&&((client.IsGPosing&&!config.ShowDuringGpose)||gameGui.GameUiHidden);
    void GpuRestore(string reason){
        lock(gpuLock){
            if(gpuSwap is not {} swap)return;
            bool ok;
            try{ok=swap.Restore();}catch(Exception ex){ok=false;reason+=" | "+ex.GetBaseException().Message;}
            gpuSwap=null;gpuPending=null;gpuFollow=false;gpuPulse=false;gpuMesh=null;gpuFollowBuiltFor=null;gpuFollowGroups=[];gpuFollowerDelta=[];gpuPushMemory=[];gpuLatestMemory=[];gpuPushShownModel=[];
            gpuStatus=(ok?T("已還原遊戲原本的頂點緩衝：","Restored the game's own vertex buffer: "):T("模型已被遊戲重新載入，只釋放了外掛的複本：","The game reloaded the model; only the plugin's copy was released: "))+reason;
        }
        ForceUiDraw(false);
    }
    // Update thread: undo the swap whenever the situation it was made for ends.
    void GpuWatch(){
        if(gpuSwap==null)return;
        if(!open)GpuRestore(T("視窗已關閉","window closed"));
        else if(client.IsGPosing!=gpuStartedInGpose)GpuRestore(T("進出 GPose","GPose entered/left"));
        else if(client.TerritoryType!=gpuZone)GpuRestore(T("換地圖","zone changed"));
    }
    // Present thread (UiBuilder.Draw, after the window): upload the newest shape.
    void GpuFrame(){
        lock(gpuLock){
            if(gpuSwap is not {} swap)return;
            try{
                if(!swap.StillOurs()){GpuRestore(T("遊戲已換掉或釋放這個模型","the game replaced or released the model"));return;}
                byte[]? data=null;
                if(gpuPulse&&!gpuFollow&&gpuMesh is {} mesh){
                    float wave=.5f+.5f*MathF.Sin((float)clock.Elapsed.TotalSeconds*MathF.Tau*.8f);
                    data=FlareBytes(swap,mesh,gpuFlare*wave);
                }else data=Interlocked.Exchange(ref gpuPending,null);
                if(data!=null)swap.Upload(data);
            }catch(Exception ex){GpuRestore(T("上傳失敗：","upload failed: ")+ex.GetBaseException().Message);}
        }
    }
    static byte[] FlareBytes(GpuVertexSwap swap,LiftMesh mesh,float amount){
        var bytes=(byte[])swap.Baseline.Clone();
        var mask=mesh.VertexMask();
        var moved=GpuVertexPatch.Flare(mesh.Points,mask,amount);
        GpuVertexPatch.WritePositions(bytes,mesh.VertexOffset,mesh.Stride,mesh.PositionOffset,mesh.Type,moved,mask);
        return bytes;
    }
    void GpuFollowOff(){
        if(!gpuFollow)return;
        gpuFollow=false;gpuFollowStatus="";
        if(gpuSwap is {} swap)Volatile.Write(ref gpuPending,swap.Baseline);
    }
    // 0.5.47: everything else of the skirt that must move with the solver.
    sealed record GpuFollowGroup(LiftMesh Mesh,GpuVertexPatch.Follow?[] Map,bool[] Moved,int Count);
    GpuFollowGroup[] gpuFollowGroups=[];
    GpuVertexPatch.Follow?[] gpuSelfFollow=[];
    Vector3[][] gpuFollowerDelta=[];
    LiftMesh? gpuFollowBuiltFor;
    string gpuFollowerSummary="",gpuPushStatus="";
    bool gpuFollowers=true,gpuFacePush=true,gpuShowFollowers=true;
    float gpuFaceGap=.003f;
    bool gpuPushHold=true,gpuPushFreeFacesOnly=true,gpuPushSpread=true,gpuPushSkinOnly=true,gpuShowPush=true,gpuPushBindTolerance=true,gpuPushLatest=true;float gpuPushMaxLift=.045f;Vector3[] gpuPushShown=[];LiftMesh? gpuSpreadFor;int[][] gpuSpreadNeighbours=[];int gpuPushPeakCount;float gpuPushPeakMm;double gpuPushPeakTime;Vector3[] gpuPushMemory=[];
    static float GpuSkirtWeight(LiftMesh m,int v){
        float sum=0;
        foreach(var w in m.SkinWeights[v])if(w.Bone>=0&&w.Bone<m.SkinPalette.Length&&m.SkinPalette[w.Bone].StartsWith("j_sk_",StringComparison.Ordinal))sum+=w.Weight;
        return sum;
    }
    void BuildGpuFollowers(LiftMesh sim){
        gpuFollowBuiltFor=sim;gpuFollowGroups=[];gpuSelfFollow=[];gpuFollowerDelta=[];
        if(sim.SkinWeights.Length!=sim.Points.Length){gpuFollowerSummary=T("這個 Mesh 沒有蒙皮權重，無法找跟隨頂點","No skin weights on this mesh; no followers");return;}
        // Same mesh: vertices no face uses (shape-key copies are stored this way).
        var referenced=new bool[sim.Points.Length];foreach(int i in sim.Indices)referenced[i]=true;
        var selfEligible=new bool[sim.Points.Length];int selfCount=0;
        for(int v=0;v<referenced.Length;v++)if(!referenced[v]&&(GpuSkirtWeight(sim,v)>=.1f||sim.AutoHanging.Length==sim.Points.Length&&sim.AutoHanging[v])){selfEligible[v]=true;selfCount++;}
        gpuSelfFollow=GpuVertexPatch.BuildFollowers(sim.Points,sim.Points,selfEligible,sourceMask:referenced);
        int self=gpuSelfFollow.Count(x=>x!=null),far=selfCount-self;
        var groups=new List<GpuFollowGroup>();var parts=new List<string>();
        foreach(var m in liftLods.FirstOrDefault(x=>x.Index==sim.Lod)?.Meshes??[]){
            if(ReferenceEquals(m,sim)||m.Role==MeshRole.Body||m.SkinWeights.Length!=m.Points.Length)continue;
            var ok=new bool[m.Points.Length];int n=0;
            for(int v=0;v<ok.Length;v++)if(GpuSkirtWeight(m,v)>=.1f){ok[v]=true;n++;}
            if(n==0)continue;
            var map=GpuVertexPatch.BuildFollowers(sim.Points,m.Points,ok);
            int got=map.Count(x=>x!=null);far+=n-got;
            if(got>0){groups.Add(new(m,map,map.Select(x=>x!=null).ToArray(),got));parts.Add($"Mesh {m.MeshId} {got}");}
        }
        gpuFollowGroups=groups.ToArray();gpuFollowerDelta=new Vector3[gpuFollowGroups.Length][];
        gpuFollowerSummary=T($"跟隨頂點：同 Mesh 未連線（形狀鍵等）{self}｜其他含裙骨權重的 Mesh：{(parts.Count>0?string.Join("、",parts):"無")}｜離物理頂點太遠而沒跟：{far}",
            $"Followers: unconnected in this mesh (shape keys etc.) {self} | other skirt-weighted meshes: {(parts.Count>0?string.Join(", ",parts):"none")} | too far to follow: {far}");
    }
    // Called with every skirt publish (window or background tick).
    void PublishGpuVertices(LiftMesh mesh,GarmentXpbd solver,bool fresh){
        if(!gpuFollow||gpuSwap is not {} swap)return;
        if(!ReferenceEquals(mesh,garmentSource)||mesh.Lod!=swap.Lod){gpuFollowStatus=T("物理的 Mesh／LOD 與替換的緩衝不同","Physics mesh/LOD differs from the swapped buffer");return;}
        if(!garmentRun){Volatile.Write(ref gpuPending,swap.Baseline);gpuFollowStatus=T("物理已暫停：顯示原本形狀","Physics paused: original shape");return;}
        if(!fresh||garmentAppliedPose is not {} pose||pose.Render.Length!=mesh.Points.Length)return;   // keep the last shape
        try{
            if(gpuFollowers&&!ReferenceEquals(gpuFollowBuiltFor,mesh))BuildGpuFollowers(mesh);
            int count=mesh.Points.Length;
            var local=new Vector3[count];var movable=new bool[count];
            for(int i=0;i<count;i++){
                if(solver.IsPinned(i)){local[i]=pose.Render[i];continue;}
                local[i]=solver.LocalVertex(i);movable[i]=true;
            }
            gpuPushStatus="";
            bool latest=gpuFacePush&&gpuPushLatest&&BodyMeshWanted&&bodySdfEnabled&&bodySdf!=null&&bodyActiveSource!=null;
            if(!latest&&gpuFacePush&&BodyMeshWanted&&bodySurface is {ActiveFaces:>0} surface){
                var toLocal=Quaternion.Conjugate(garmentRotation);
                var aux=bodyActiveSource?.AuxiliaryFaces??[];
                var solid=bodySdfEnabled&&bodySdfLive?bodySdf:null;
                GpuVertexPatch.SkinProbe probe=(Vector3 p,out float signed,out Vector3 normal)=>{
                    normal=default;signed=0;
                    var world=Cloth.World(p,garmentOrigin,garmentRotation);
                    // 0.5.62: the solid skin answers at any depth and has no open edges.
                    if(solid!=null){if(!solid.Query(world,out signed,out var solidNormal))return false;normal=Vector3.Transform(solidNormal,toLocal);return true;}
                    if(!surface.Query(world,.08f,out int face,out _))return false;
                    // 0.5.52: an open skin edge (top of a leg-only skin, shorts
                    // rim) has no inside; a sample past it is not a contact.
                    if(!surface.Evaluate(world,face,out _,out var skinNormal,out _,out signed))return false;
                    // 0.5.54: shorts/leg faces inside the garment model are not skin.
                    if(gpuPushSkinOnly&&aux.Length==surface.FaceCount&&aux[face])return false;
                    normal=Vector3.Transform(skinNormal,toLocal);return true;
                };
                var before=(Vector3[])local.Clone();
                float[]? tolerance=null;
                if(gpuPushBindTolerance){
                    tolerance=new float[count];var overlap=surface.RestOverlap;
                    for(int i=0;i<count;i++){int node=i<solver.VertexToNode.Length?solver.VertexToNode[i]:-1;tolerance[i]=overlap!=null&&node>=0&&node<overlap.Length?overlap[node]:float.PositiveInfinity;}
                }
                int pushed=GpuVertexPatch.PushFacesOut(local,gpuPushBindTolerance?null:pose.Render,mesh.Indices,movable,probe,garmentSettings.Gap+gpuFaceGap,out float maxPush,requireAllMovable:gpuPushFreeFacesOnly,maxLift:gpuPushMaxLift,tolerance:tolerance);
                if(gpuPushHold||gpuPushSpread){
                    var push=new Vector3[count];for(int i=0;i<count;i++)push[i]=local[i]-before[i];
                    if(gpuPushSpread){
                        if(!ReferenceEquals(gpuSpreadFor,mesh)){gpuSpreadNeighbours=GpuVertexPatch.Neighbours(mesh.Points,.03f);gpuSpreadFor=mesh;}
                        GpuVertexPatch.SpreadPush(push,mesh.Points,gpuSpreadNeighbours,movable,.03f);
                    }
                    if(gpuPushHold){
                        if(gpuPushMemory.Length!=count)gpuPushMemory=new Vector3[count];
                        GpuVertexPatch.HoldPush(push,gpuPushMemory);
                    }
                    for(int i=0;i<count;i++)if(movable[i])local[i]=before[i]+push[i];
                }
                var shown=new List<Vector3>();
                for(int i=0;i<count;i++)if(movable[i]&&Vector3.DistanceSquared(local[i],before[i])>1e-6f)shown.Add(local[i]);
                gpuPushShown=shown.ToArray();
                // Show the largest push of the last ~second so the number does not blink.
                var nowPush=clock.Elapsed.TotalSeconds;
                if(pushed>=gpuPushPeakCount||nowPush-gpuPushPeakTime>1){gpuPushPeakCount=pushed;gpuPushPeakMm=maxPush*1000;gpuPushPeakTime=nowPush;}
                else gpuPushPeakMm=Math.Max(gpuPushPeakMm,maxPush*1000);
                gpuPushStatus=T($"｜三角面推出（近 1 秒最多）：{gpuPushPeakCount} 個頂點，{gpuPushPeakMm:F0} mm",$" | face push (peak, last second): {gpuPushPeakCount} vertices, {gpuPushPeakMm:F0} mm");
            }
            var delta=new Vector3[count];var moved=new bool[count];
            for(int i=0;i<count;i++)if(movable[i]){delta[i]=Vector3.Transform(local[i]-pose.Render[i],pose.Pelvis);moved[i]=true;}
            if(latest&&!LatestPosePush(mesh,solver,delta,movable))gpuPushStatus=T("｜最新姿勢檢查暫時無法使用","| latest-pose check unavailable");
            if(gpuFollowers&&gpuSelfFollow.Length==count)
                for(int v=0;v<count;v++)if(gpuSelfFollow[v] is {} f){delta[v]=GpuVertexPatch.Blend(f,delta);moved[v]=true;}
            var offsets=GarmentSkinning.BindOffsets(delta,mesh.SkinWeights,mesh.SkinPalette,garmentBoneProbe.SkinReference,garmentBoneProbe.SkinCurrent,garmentDeform);
            var bind=new Vector3[count];float worst=0;
            for(int i=0;i<count;i++){bind[i]=mesh.Points[i]+offsets[i];worst=Math.Max(worst,offsets[i].Length());}
            var bytes=(byte[])swap.Baseline.Clone();
            int n=GpuVertexPatch.WritePositions(bytes,mesh.VertexOffset,mesh.Stride,mesh.PositionOffset,mesh.Type,bind,moved);
            int others=0,failed=0;
            if(gpuFollowers)for(int g=0;g<gpuFollowGroups.Length;g++){
                var group=gpuFollowGroups[g];var m=group.Mesh;
                var fd=new Vector3[m.Points.Length];
                for(int v=0;v<fd.Length;v++)if(group.Map[v] is {} f)fd[v]=GpuVertexPatch.Blend(f,delta);
                try{
                    var off=GarmentSkinning.BindOffsets(fd,m.SkinWeights,m.SkinPalette,garmentBoneProbe.SkinReference,garmentBoneProbe.SkinCurrent,garmentDeform);
                    var b=new Vector3[fd.Length];for(int v=0;v<b.Length;v++)b[v]=m.Points[v]+off[v];
                    others+=GpuVertexPatch.WritePositions(bytes,m.VertexOffset,m.Stride,m.PositionOffset,m.Type,b,group.Moved);
                    gpuFollowerDelta[g]=fd;
                }catch(ArgumentException){failed++;gpuFollowerDelta[g]=[];}
            }
            Volatile.Write(ref gpuPending,bytes);gpuFollowFrames++;
            gpuFollowStatus=T($"跟隨物理：{n} 個頂點＋跟隨 {others}{(failed>0?$"（{failed} 個 Mesh 失敗）":"")}｜最大位移 {worst*100:F1} cm｜已更新 {gpuFollowFrames} 次",
                $"Following physics: {n} vertices + {others} followers{(failed>0?$" ({failed} meshes failed)":"")} | max offset {worst*100:F1} cm | {gpuFollowFrames} updates")+gpuPushStatus;
        }catch(Exception ex){gpuFollowStatus=T("這一幀略過：","Frame skipped: ")+ex.GetBaseException().Message;}
    }
    void DrawGpuPushOverlay(Matrix4x4 toWorld,Matrix4x4 modelToWorld){
        if(!gpuFollow||!gpuFacePush||!gpuShowPush)return;
        var drawList=ImGui.GetBackgroundDrawList(ImGui.GetMainViewport());
        foreach(var p in gpuPushShown){var w=Vector3.Transform(p,toWorld);if(gameGui.WorldToScreen(w,out var s))drawList.AddCircleFilled(s,3,0xE02020FFu);}
        foreach(var p in gpuPushShownModel){var w=Vector3.Transform(p,modelToWorld);if(gameGui.WorldToScreen(w,out var s))drawList.AddCircleFilled(s,3,0xE02020FFu);}
    }
    // 0.5.67: the solver runs ~30 ms behind (interpolated pose) and the upload
    // shows one frame later, so in fast moves the leg is already elsewhere. The
    // final shape is checked against the LATEST body pose, in model space,
    // exactly as the game will draw it: skin_now(points) + delta.
    BodySdf? gpuLatestSdf;BodySdf? gpuLatestSdfFor;Vector3[] gpuPushShownModel=[];Vector3[] gpuLatestMemory=[];
    bool LatestPosePush(LiftMesh mesh,GarmentXpbd solver,Vector3[] delta,bool[] movable){
        var sdf=bodySdf;var source=bodyActiveSource;var reference=garmentBoneProbe.SkinReference;var current=garmentBoneProbe.SkinCurrent;
        gpuPushShown=[];
        if(sdf==null||source==null||reference.Length==0||current.Length!=reference.Length||sdf.VertexCount!=source.Points.Length)return false;
        var valid=new bool[source.Points.Length];
        var bodyNow=GarmentSkinning.SkinTolerant(source.Points,source.Weights,source.Palette,reference,current,valid,out _,bodyDeform);
        if(!ReferenceEquals(gpuLatestSdfFor,sdf)){gpuLatestSdf=sdf.Twin();gpuLatestSdfFor=sdf;}
        var twin=gpuLatestSdf!;twin.Update(bodyNow,valid);
        int count=mesh.Points.Length;
        var skinNow=GarmentSkinning.Skin(mesh.Points,mesh.SkinWeights,mesh.SkinPalette,reference,current,garmentDeform);
        var final=new Vector3[count];for(int i=0;i<count;i++)final[i]=skinNow[i]+(movable[i]?delta[i]:Vector3.Zero);
        float[]? tolerance=null;
        if(gpuPushBindTolerance&&bodySdfTolerance is {} nodeTol){
            tolerance=new float[count];
            for(int i=0;i<count;i++){int node=i<solver.VertexToNode.Length?solver.VertexToNode[i]:-1;tolerance[i]=node>=0&&node<nodeTol.Length?nodeTol[node]:float.PositiveInfinity;}
        }
        float gap=garmentSettings.Gap+gpuFaceGap;
        GpuVertexPatch.SkinProbe probe=(Vector3 p,out float signed,out Vector3 normal)=>twin.Query(p,out signed,out normal);
        var before=(Vector3[])final.Clone();
        // Vertices first (the solver checked them against the older pose), then faces.
        int vertexPushed=0;float maxPush=0;
        for(int i=0;i<count;i++){
            if(!movable[i]||!twin.Query(final[i],out float d,out var n))continue;
            float need=Math.Min(gap,tolerance?[i]??gap);
            if(d>=need)continue;float lift=need-d;if(lift>gpuPushMaxLift)continue;
            final[i]+=n*lift;vertexPushed++;maxPush=Math.Max(maxPush,lift);
        }
        int pushed=GpuVertexPatch.PushFacesOut(final,null,mesh.Indices,movable,probe,gap,out float facePush,requireAllMovable:gpuPushFreeFacesOnly,maxLift:gpuPushMaxLift,tolerance:tolerance);
        maxPush=Math.Max(maxPush,facePush);
        var push=new Vector3[count];for(int i=0;i<count;i++)push[i]=final[i]-before[i];
        if(gpuPushSpread){
            if(!ReferenceEquals(gpuSpreadFor,mesh)){gpuSpreadNeighbours=GpuVertexPatch.Neighbours(mesh.Points,.03f);gpuSpreadFor=mesh;}
            GpuVertexPatch.SpreadPush(push,mesh.Points,gpuSpreadNeighbours,movable,.03f);
        }
        if(gpuPushHold){if(gpuLatestMemory.Length!=count)gpuLatestMemory=new Vector3[count];GpuVertexPatch.HoldPush(push,gpuLatestMemory);}
        var shown=new List<Vector3>();
        for(int i=0;i<count;i++){
            if(!movable[i])continue;
            delta[i]+=push[i];
            if(push[i].LengthSquared()>1e-6f)shown.Add(before[i]+push[i]);
        }
        gpuPushShownModel=shown.ToArray();
        int total=Math.Max(pushed,vertexPushed);
        var now=clock.Elapsed.TotalSeconds;
        if(total>=gpuPushPeakCount||now-gpuPushPeakTime>1){gpuPushPeakCount=total;gpuPushPeakMm=maxPush*1000;gpuPushPeakTime=now;}
        else gpuPushPeakMm=Math.Max(gpuPushPeakMm,maxPush*1000);
        float worstFit=twin.Segments.Where(s=>s.Valid).Select(s=>s.FitError).DefaultIfEmpty(0).Max();
        gpuPushStatus=T($"｜最新姿勢推出（近 1 秒最多）：{gpuPushPeakCount} 個頂點，{gpuPushPeakMm:F0} mm（跟隨誤差 {worstFit*1000:F0} mm）",
            $" | latest-pose push (peak, last second): {gpuPushPeakCount} vertices, {gpuPushPeakMm:F0} mm (fit {worstFit*1000:F0} mm)");
        return true;
    }
    // Purple: the other geometry moved with the solver (drawn with the window's wireframe).
    void DrawGpuFollowerOverlay(Matrix4x4 modelToWorld){
        if(!gpuFollow||!gpuFollowers||!gpuShowFollowers||gpuFollowGroups.Length==0||garmentBoneProbe.SkinReference.Length==0)return;
        var drawList=ImGui.GetBackgroundDrawList(ImGui.GetMainViewport());int budget=3000;
        for(int g=0;g<gpuFollowGroups.Length&&g<gpuFollowerDelta.Length;g++){
            var group=gpuFollowGroups[g];var m=group.Mesh;var fd=gpuFollowerDelta[g];
            if(fd==null||fd.Length!=m.Points.Length)continue;
            Vector3[] skinned;var valid=new bool[m.Points.Length];
            try{skinned=GarmentSkinning.SkinTolerant(m.Points,m.SkinWeights,m.SkinPalette,garmentBoneProbe.SkinReference,garmentBoneProbe.SkinCurrent,valid,out _,garmentDeform);}catch(ArgumentException){continue;}
            var screen=new Vector2[m.Points.Length];var state=new byte[m.Points.Length];
            bool P(int v){
                if(state[v]==0){var w=Vector3.Transform(skinned[v]+fd[v],modelToWorld);state[v]=(byte)(valid[v]&&float.IsFinite(w.LengthSquared())&&gameGui.WorldToScreen(w,out screen[v])?1:2);}
                return state[v]==1;
            }
            for(int f=0;f+2<m.Indices.Length&&budget>0;f+=3){
                int a=m.Indices[f],b=m.Indices[f+1],c=m.Indices[f+2];
                if(!group.Moved[a]&&!group.Moved[b]&&!group.Moved[c])continue;
                if(!P(a)||!P(b)||!P(c))continue;
                drawList.AddTriangle(screen[a],screen[b],screen[c],0xC0FF60E0u,1);budget--;
            }
        }
    }
    string GpuDiagnostics()=>string.Join("\n",new[]{
        "XIV Cloth Physics 0.5.75",$"model: {ModelPathNow} | mesh {garmentSource?.MeshId} LOD{garmentSource?.Lod} | {garmentSource?.Points.Length} v",
        "racial: "+racialStatus+$" | inherit parent {racialInheritParent}",
        $"swap: {(gpuSwap is {} s?$"LOD{s.Lod} {s.ByteWidth} bytes, {s.Slots.Length} slots, {s.Uploads} uploads":"none")}",
        $"follow {gpuFollow} A {gpuFollowers} B {gpuFacePush} skin-only {gpuPushSkinOnly} latest {gpuPushLatest} bind-tol {gpuPushBindTolerance} maxlift {gpuPushMaxLift*100:F1}cm hold {gpuPushHold} free-only {gpuPushFreeFacesOnly} spread {gpuPushSpread} gap {gpuFaceGap*1000:F0}mm",
        $"slot {meshSlot} | {autoLegsStatus}","collision: "+garmentCollisionStatus+(garmentGravityStatus.Length>0?" | gravity: "+garmentGravityStatus:""),"probe: "+garmentBoneProbe.Status+" | split: "+(garmentSource?.AutoStatus??"")+$" | cloth pieces {garment?.Components} (unpinned, frozen {garment?.OrphanComponents})",bodySourceStatus,garmentPelvisFitStatus,bodyFitStatus,BodySdfLiveStatus(),$"deep targets {garmentDeepTargets} autofit {bodyAutoFit} ground {garmentGround} ({garment?.GroundContacts}) smooth {garmentSmoothJumps} {garmentJumpSeconds:F1}s jumps {garmentJumpCount} last {garmentLastJump*100:F0}cm solver {garmentMs:F1}ms faces {garment?.SurfaceFaceCount} verts {garment?.P.Length} keep sides {garmentKeepSides} flips {garmentSideFlips} through-leg {garmentThroughLeg} held {garmentThroughLegCount:F0} untrap-held {garment?.UntrapHeldBack} guide-aware {garmentGuide.ContactAware} untrap {bodyUntrap} body-surface {bodySurface?.ActiveFaces} band {bodyBand*1000:F0}mm core x{bodyCoreScale:F2} residual {garment?.BodySurfaceResidual} ({garment?.BodySurfaceDepth*1000:F1}mm)",gpuFollowStatus,gpuFollowerSummary,gpuStatus,gpuVerifyStatus,bodySourceStatus,bodySkinStatus}.Where(x=>!string.IsNullOrEmpty(x)));
    void DrawGpuVertexControls(LiftMesh mesh){
        if(!ImGui.CollapsingHeader(T("P3：直接改寫頂點（分步工具）","P3: vertex rewrite (step tools)")))return;
        EnsureGpuDraw();
        ImGui.TextWrapped(T("不再透過 12 根裙骨，而是把物理結果直接寫進遊戲的頂點緩衝，讓實際裙子照綠線變形。遊戲原本的緩衝不能改，所以先換成一份可寫的複本；隨時可以還原。",
            "Instead of the 12 skirt bones, the physics result is written straight into the game's vertex buffer so the real skirt follows the green wireframe. The game's buffer is read-only, so it is swapped for a writable copy; restore at any time."));
        ImGui.TextWrapped(T("注意：穿同一件衣服的其他角色也會一起變；光影（法線）不會重算；換裝、進出 GPose、換地圖或關閉視窗會自動還原。第一次測試前建議先存好 Brio 場景。",
            "Note: other actors wearing the same item change too; normals are not recomputed; outfit change, entering/leaving GPose, zone change or closing the window restores automatically. Save your Brio scene before the first test."));
        uint size=mesh.Lod<loadedVertexBufferSizes.Length?loadedVertexBufferSizes[mesh.Lod]:0;
        byte[]? mdl=mesh.Lod<loadedLodVertexData.Length?loadedLodVertexData[mesh.Lod]:null;
        nint? actor=GarmentSourceAddress();
        if(gpuSwap==null){
            if(ImGui.Button(T("步驟 2：讀回比對（只讀）","Step 2: read back and compare (read-only)"))){
                try{gpuVerifyStatus=actor is {} a&&mdl!=null&&size>0?GpuVertexSwap.Verify(a,meshSlot,mesh.Lod,size,mdl):"No actor or MDL data";}
                catch(Exception ex){gpuVerifyStatus="Read back failed: "+ex.GetBaseException().Message;}
            }
            if(gpuVerifyStatus.Length>0)ImGui.TextWrapped(gpuVerifyStatus);
            ImGui.SliderFloat(T("測試外推量 (m)","Test flare (m)"),ref gpuFlare,-.05f,.20f,"%.2f");
            if(ImGui.Button(T("步驟 3：換成可寫緩衝並把裙擺外推","Step 3: swap in a writable buffer and flare the hem"))){
                try{
                    if(actor is not {} a||mdl==null||size==0)throw new InvalidOperationException("No actor or MDL data");
                    if(mesh.SelectedFaceCount==0)throw new InvalidOperationException(T("先選取布料","Select the cloth first"));
                    lock(gpuLock){
                        gpuSwap=GpuVertexSwap.Create(a,meshSlot,mesh.Lod,size,mdl);
                        gpuMesh=mesh;gpuStartedInGpose=client.IsGPosing;gpuZone=client.TerritoryType;gpuFollowFrames=0;
                        gpuPending=FlareBytes(gpuSwap,mesh,gpuFlare);
                    }
                    ForceUiDraw(true);
                    gpuStatus=T($"已替換 LOD{mesh.Lod} 頂點緩衝（{gpuSwap.ByteWidth} bytes，{gpuSwap.Slots.Length} 個指標）。看實際裙子有沒有外擴。",
                        $"Swapped the LOD{mesh.Lod} vertex buffer ({gpuSwap.ByteWidth} bytes, {gpuSwap.Slots.Length} pointer slot). Check whether the real skirt flares out.");
                }catch(Exception ex){gpuStatus=T("替換失敗：","Swap failed: ")+ex.GetBaseException().Message;}
            }
        }else{
            var swap=gpuSwap;
            ImGui.TextWrapped(T($"已替換 LOD{swap.Lod}｜已上傳 {swap.Uploads} 次",$"Swapped LOD{swap.Lod} | {swap.Uploads} uploads"));
            if(!gpuFollow){
                if(ImGui.SliderFloat(T("測試外推量 (m)","Test flare (m)"),ref gpuFlare,-.05f,.20f,"%.2f")&&gpuMesh is {} m)Volatile.Write(ref gpuPending,FlareBytes(swap,m,gpuFlare));
                ImGui.Checkbox(T("每幀脈動（測試每幀更新）","Pulse every frame (tests per-frame updates)"),ref gpuPulse);
            }
            bool follow=gpuFollow;
            if(ImGui.Checkbox(T("步驟 4：實際裙子跟隨物理（取代 Brio 裙骨寫回）","Step 4: real skirt follows the physics (replaces Brio skirt bones)"),ref follow)){
                if(follow){
                    if(!ReferenceEquals(mesh,garmentSource)||mesh.Lod!=swap.Lod)gpuFollowStatus=T("請先用這個 Mesh 啟動物理","Start the physics on this mesh first");
                    else{StopSkirtWrite();skirtWriteStatus="";gpuPulse=false;gpuFollow=true;gpuFollowFrames=0;gpuFollowBuiltFor=null;gpuFollowStatus=T("等待物理更新…","Waiting for a physics step…");}
                }else GpuFollowOff();
            }
            if(gpuFollow&&gpuFollowStatus.Length>0)ImGui.TextWrapped(gpuFollowStatus);
            if(gpuFollow){
                if(ImGui.Checkbox(T("A. 物理沒有模擬到的裙子部分（內層、裙擺厚度、形狀鍵、其他 Mesh）跟著最近的物理頂點走","A. Skirt parts the solver does not own (inner layer, hem thickness, shape keys, other meshes) follow the nearest solver vertices"),ref gpuFollowers))gpuFollowBuiltFor=null;
                if(gpuFollowers){
                    if(gpuFollowerSummary.Length>0)ImGui.TextWrapped(gpuFollowerSummary);
                    ImGui.Checkbox(T("顯示這些跟隨的部分（紫線，需開啟下方的即時線框）","Show the followers (purple; needs the live wireframe below)"),ref gpuShowFollowers);
                }
                ImGui.Checkbox(T("B. 寫入前檢查三角面中心與邊的中點，切進身體的地方往外推","B. Before writing, check face centres and edge midpoints; push out where a face cuts into the body"),ref gpuFacePush);
                if(gpuFacePush)ImGui.Checkbox(T("B 用最新姿勢檢查（0.5.67：物理用的姿勢落後約 30 ms，快速移動時用遊戲當下要畫的腿位置再推一次；需要實心皮膚）","B checks against the latest pose (0.5.67: the solver's pose lags ~30 ms; in fast moves, push again against where the game will draw the legs now; needs solid skin)"),ref gpuPushLatest);
                if(gpuFacePush){
                    float mm=gpuFaceGap*1000;
                    if(ImGui.SliderFloat(T("B 的額外間距 (mm)","Extra gap for B (mm)"),ref mm,0,15,"%.0f"))gpuFaceGap=Math.Clamp(mm,0,15)/1000;
                    if(!BodyMeshWanted)ImGui.TextWrapped(T("B 需要「與實際身體（Bibo+）碰撞」。","B needs body (Bibo+) collision."));
                    ImGui.Checkbox(T("B 的推出慢慢淡出（0.5.49，防止推出時有時無造成閃爍）","Fade B's push out slowly (0.5.49, stops on/off flicker)"),ref gpuPushHold);
                    ImGui.Checkbox(T("B 只檢查三個頂點都會動的面（0.5.50，避開接在固定區／安全褲上的面）","B checks only faces whose three vertices all move (0.5.50, skips faces attached to pinned areas / shorts)"),ref gpuPushFreeFacesOnly);
                    ImGui.Checkbox(T("B 的推出分給 3 cm 內的鄰近頂點（0.5.53，百褶疊在一起的布層一起動，避免閃爍）","Share B's push with vertices within 3 cm (0.5.53, folded pleat layers move together, no flicker)"),ref gpuPushSpread);
                    ImGui.Checkbox(T("B 只對真正的皮膚，忽略衣物模型內的安全褲／腿部（0.5.54）","B uses real skin only, ignoring shorts/legs inside the garment model (0.5.54)"),ref gpuPushSkinOnly);
                    ImGui.Checkbox(T("B 只容許模型「原本姿勢」就有的穿插（0.5.57；之前會連張腿時骨骼帶出的穿模也一起容許，等於沒推）","B tolerates only clipping the model has in its bind pose (0.5.57; before, it also excused the clipping the bones cause when the legs spread)"),ref gpuPushBindTolerance);
                    float liftCm=gpuPushMaxLift*100;
                    if(ImGui.SliderFloat(T("B 單次最多推出 (cm)（太大可能從大腿另一側推出）","B max push (cm) (too large may push out the far side of the thigh)"),ref liftCm,1,8,"%.1f"))gpuPushMaxLift=Math.Clamp(liftCm,1,8)/100;
                    ImGui.Checkbox(T("顯示 B 推出的位置（紅點，需開啟即時線框）","Show where B pushes (red dots; needs the live wireframe)"),ref gpuShowPush);
                }
            }
            if(gpuFollow)ImGui.TextWrapped(T("需要「推薦物理設定」（蒙皮動態固定點＋姿勢同步）。Brio 裙骨寫回會自動關閉，兩者不能同時開。",
                "Needs the recommended physics (skinned pins + pose sync). Brio skirt-bone writeback is turned off; the two cannot run together."));
            if(ImGui.Button(T("還原遊戲原本的緩衝","Restore the game's buffer")))GpuRestore(T("手動","manual"));
            ImGui.SameLine();
            if(ImGui.Button(T("複製診斷資訊","Copy diagnostics")))ImGui.SetClipboardText(GpuDiagnostics());
        }
        if(gpuStatus.Length>0)ImGui.TextWrapped(gpuStatus);
        if(ImGui.CollapsingHeader(T("步驟 1：GPU 緩衝探測（唯讀）","Step 1: GPU buffer probe (read-only)")))DrawVertexBufferProbe();
    }
    void DrawVertexBufferProbe(){
        if(ImGui.Button(T("探測目前部位的 GPU 緩衝","Probe GPU buffers of the current slot"))){
            try{
                vertexProbeReport=GarmentSourceAddress() is {} address?SkeletonProbe.ProbeVertexBuffers(address,meshSlot,loadedVertexBufferSizes,loadedIndexBufferSizes):["No actor"];
            }catch(Exception ex){vertexProbeReport=["Probe failed: "+ex.GetBaseException().Message];}
        }
        if(vertexProbeReport.Count>0){
            ImGui.SameLine();
            if(ImGui.Button(T("複製結果","Copy result")))ImGui.SetClipboardText(string.Join("\n",vertexProbeReport));
            foreach(var line in vertexProbeReport.Take(80))ImGui.TextWrapped(line);
        }
    }
    uint[] loadedVertexBufferSizes=[],loadedIndexBufferSizes=[];
    List<string> vertexProbeReport=[];
}
