using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace XIVClothPhysics;
public sealed partial class Plugin {
    BrioSkirtLayer? skirtLayer;
    string skirtWriteStatus="",skirtFitStatus="";
    bool skirtRotationFit,skirtLocalRotation,showFitPreview,skirtCollisionFit=true;
    int skirtFitFixed;
    float[] skirtFitPriority=[];
    Vector3[] skirtFitPreview=[];
    double nextSkirtWrite;
    void StopSkirtWrite(){skirtLayer?.Dispose();skirtLayer=null;}
    void DrawSkirtWrite(LiftMesh mesh,GarmentXpbd solver,bool fresh){
        bool enabled=skirtLayer!=null;
        if(ImGui.Checkbox(T("將 XPBD 寫回 Brio 角色裙骨","Apply XPBD to Brio actor skirt bones"),ref enabled)){
            if(!enabled){StopSkirtWrite();skirtWriteStatus="";}
            else try{
                GpuFollowOff();
                if(!client.IsGPosing||ResolveGarmentActor() is not {} actor||objects[actor.Key.Index] is not {} target||
                   !ReferenceEquals(garmentSource,mesh)||mesh.SelectedFaceCount==0)
                    throw new InvalidOperationException("請在 GPose 選好 Brio 角色及完整布料 Mesh");
                if(!mesh.SkinWeights.SelectMany(w=>w).Any(w=>mesh.SkinPalette[w.Bone].StartsWith("j_sk_",StringComparison.Ordinal)))
                    throw new InvalidOperationException("此 Mesh 沒有加權的 j_sk_ 裙骨");
                var key=actor.Key;
                int writeSlot=meshSlot;string writePath=loadedPath;
                skirtLayer=new(target,key,()=>open&&client.IsGPosing&&garmentRun&&!garmentPoseInterrupted&&
                    garmentSkinPins&&garmentSyncPose&&!garmentPureSkin&&garmentMotion==2&&
                    garmentGposeSelected==key&&garmentRootActor==key&&ReferenceEquals(garmentSource,mesh)&&
                    meshSlot==writeSlot&&loadedPath==writePath);
                nextSkirtWrite=0;skirtWriteStatus="";
            }catch(Exception ex){skirtWriteStatus=ex.GetBaseException().Message;}
        }
        PublishSkirtWrite(mesh,solver,fresh);
        if(skirtWriteStatus.Length>0)ImGui.TextWrapped(skirtWriteStatus);
        if(ImGui.Checkbox(T("以旋轉擬合裙骨（實驗，目前不建議開啟：Brio 的旋轉套用方式尚未確認，實測反而增加抖動與穿模）","Fit skirt bones with rotation (experimental, not recommended yet: Brio's rotation handling is unconfirmed and it added jitter in testing)"),ref skirtRotationFit))nextSkirtWrite=0;
        if(skirtRotationFit){
            ImGui.Checkbox(T("旋轉以骨骼本地座標套用（裙子轉向怪異時切換這個）","Apply rotation in the bone's local frame (toggle if the skirt turns the wrong way)"),ref skirtLocalRotation);
            if(skirtLayer is {} l&&!l.RotationSupported)ImGui.TextWrapped(T("這版 Brio 不支援旋轉寫入，只會套用平移。","This Brio build does not accept rotations; translations only."));
        }
        if(ImGui.Checkbox(T("碰撞感知擬合（0.5.42）：裙骨擬合後若仍會穿進皮膚，優先把那些地方推出去","Collision-aware fit (0.5.42): if the fitted skirt still enters the skin, those spots get priority"),ref skirtCollisionFit))nextSkirtWrite=0;
        ImGui.Checkbox(T("顯示裙骨實際能做到的形狀（橘線）","Show the shape the skirt bones can reach (orange)"),ref showFitPreview);
        if(skirtFitStatus.Length>0)ImGui.TextWrapped(skirtFitStatus);
    }
    // Non-UI part; also called from the frame update when the window is not drawn.
    void PublishSkirtWrite(LiftMesh mesh,GarmentXpbd solver,bool fresh){
        PublishGpuVertices(mesh,solver,fresh);
        if(skirtLayer is {} layer){
            if(layer.Error is {} error){StopSkirtWrite();skirtWriteStatus=error;}
            else if(fresh&&clock.Elapsed.TotalSeconds>=nextSkirtWrite&&garmentAppliedPose is {} pose){
                nextSkirtWrite=clock.Elapsed.TotalSeconds+.033;
                var delta=new Vector3[mesh.Points.Length];
                for(int i=0;i<delta.Length;i++)if(!solver.IsPinned(i))
                    delta[i]=Vector3.Transform(solver.LocalVertex(i)-pose.Nodes[solver.VertexToNode[i]],pose.Pelvis);
                // Current skinned positions (model space) and skirt-bone heads, for the rigid fit and the preview.
                var vertex=new Vector3[delta.Length];
                for(int i=0;i<vertex.Length;i++)vertex[i]=Vector3.Transform(pose.Render[i],pose.Pelvis)+pose.PelvisTranslation;
                var bones=SkinCurrentForTargets();var heads=new Dictionary<string,Vector3>(StringComparer.Ordinal);var boneTurn=new Dictionary<string,Quaternion>(StringComparer.Ordinal);
                foreach(var b in bones)if(b.Name.StartsWith("j_sk_",StringComparison.Ordinal)&&heads.TryAdd(b.Name,b.Position))boneTurn[b.Name]=b.Rotation;
                layer.LocalRotation=skirtLocalRotation;
                Dictionary<string,SkirtFit.BoneMotion> motion;
                bool rotate=skirtRotationFit&&layer.RotationSupported;
                var surface=skirtCollisionFit&&BodyMeshWanted?bodySurface:null;
                skirtFitFixed=0;
                if(heads.Count>0&&(rotate||surface!=null&&surface.ActiveFaces>0)){
                    // Translation-only is the same solve with rotation made very expensive.
                    float rotationCost=rotate?.002f:1e4f;
                    motion=SkirtFit.FitRigid(mesh.SkinPalette,mesh.SkinWeights,delta,vertex,heads,.2f,rotationCost);
                    if(surface!=null&&surface.ActiveFaces>0){
                        // Collision-aware refit: where the reachable shape would sit inside
                        // the skin, aim that vertex just outside it and weight it up.
                        // 0.5.43: smooth and remembered, so the set of prioritised
                        // vertices does not flip between publishes (that made the hem shake).
                        var aim=(Vector3[])delta.Clone();var weight=Enumerable.Repeat(1f,delta.Length).ToArray();
                        if(skirtFitPriority.Length!=delta.Length)skirtFitPriority=new float[delta.Length];
                        var toLocal=Quaternion.Conjugate(pose.Pelvis);var toGarment=Quaternion.Conjugate(garmentRotation);
                        var reach=SkirtFit.Predict(mesh.SkinPalette,mesh.SkinWeights,vertex,heads,motion);int fixedNow=0;
                        float gap=garmentSettings.Gap,soft=.012f;
                        for(int i=0;i<delta.Length;i++){
                            float priority=skirtFitPriority[i]*.85f;
                            if(!solver.IsPinned(i)){
                                var world=Cloth.World(pose.Render[i]+Vector3.Transform(reach[i],toLocal),garmentOrigin,garmentRotation);
                                if(surface.Query(world,.045f,out int face,out float signed)&&signed<gap+soft){
                                    // 0 when soft above the skin, 1 at the skin and below.
                                    float t=Math.Clamp((gap+soft-signed)/soft,0,1);t=t*t*(3-2*t);
                                    surface.Evaluate(world,face,out _,out var normal,out _,out _);
                                    float lift=Math.Max(0,gap+.004f-signed);
                                    aim[i]=delta[i]+Vector3.Transform(Vector3.Transform(normal*lift,toGarment),pose.Pelvis);
                                    priority=Math.Max(priority,t);if(t>.5f)fixedNow++;
                                }
                            }else priority=0;
                            skirtFitPriority[i]=priority;weight[i]=1+7*priority;
                        }
                        skirtFitFixed=fixedNow;
                        if(skirtFitPriority.Any(x=>x>.01f))motion=SkirtFit.FitRigid(mesh.SkinPalette,mesh.SkinWeights,aim,vertex,heads,.2f,rotationCost,weight);
                    }
                    if(rotate)layer.Publish(motion.ToDictionary(x=>x.Key,x=>x.Value.Translation),
                        motion.ToDictionary(x=>x.Key,x=>(x.Value.Quaternion,boneTurn.GetValueOrDefault(x.Key,Quaternion.Identity))));
                    else layer.Publish(motion.ToDictionary(x=>x.Key,x=>x.Value.Translation));
                }else{
                    var shifts=SkirtFit.Fit(mesh.SkinPalette,mesh.SkinWeights,delta);
                    layer.Publish(shifts);
                    motion=shifts.ToDictionary(x=>x.Key,x=>new SkirtFit.BoneMotion(x.Value,Vector3.Zero));
                }
                skirtWriteStatus=$"{motion.Count} 裙骨 | Brio 姿勢幀 {layer.Frames}";
                // How far the reachable shape is from the physics (only simulated vertices).
                var predicted=SkirtFit.Predict(mesh.SkinPalette,mesh.SkinWeights,vertex,heads,motion);
                float worst=0;double sq=0;int counted=0;
                for(int i=0;i<delta.Length;i++){if(solver.IsPinned(i))continue;float e=Vector3.Distance(delta[i],predicted[i]);worst=Math.Max(worst,e);sq+=e*e;counted++;}
                skirtFitStatus=T($"裙骨能表現的形狀與物理結果差距：平均 {Math.Sqrt(sq/Math.Max(1,counted))*1000:F0} mm，最大 {worst*1000:F0} mm（{(skirtRotationFit&&layer.RotationSupported?"平移＋旋轉":"只有平移")}）",
                    $"Gap between reachable shape and physics: RMS {Math.Sqrt(sq/Math.Max(1,counted))*1000:F0} mm, max {worst*1000:F0} mm ({(skirtRotationFit&&layer.RotationSupported?"translation+rotation":"translation only")})")+
                    T($"｜擬合後仍貼進皮膚而被優先處理的頂點：{skirtFitFixed}",$" | vertices pulled out of the skin by the fit: {skirtFitFixed}");
                if(skirtFitPreview.Length!=delta.Length)skirtFitPreview=new Vector3[delta.Length];
                var back=Quaternion.Conjugate(pose.Pelvis);
                for(int i=0;i<delta.Length;i++)skirtFitPreview[i]=pose.Render[i]+Vector3.Transform(predicted[i],back);
            }
        }
    }
}
