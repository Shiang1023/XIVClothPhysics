using Dalamud.Bindings.ImGui;
using System.Numerics;
namespace XIVClothPhysics;

// P1: collide the simulated garment with the actual body skin (Bibo+ etc.)
// skinned by the same sampled pose as the garment. CPU only; no game writes.
public sealed partial class Plugin {
    BodySurfaceSource? bodyCaptured,bodyActiveSource;
    BodySurface? bodySurface;
    bool bodyMeshCollision=true,bodyShowSurface=true,bodyInvertNormals;
    // 0.5.61: band .03 -> .05. Between the skin band and the capsule core
    // (0.8 of the fitted thigh radius) lay a dead zone where buried cloth was
    // pushed by nothing; at the thick thigh root it was ~4 cm deep.
    float bodyBand=.05f,bodyLimit=.02f,bodyCoreScale=.8f;
    Vector3[] bodyLocal=[],bodyWorld=[];
    bool[] bodyValid=[];
    int bodyMissingBones,bodySkinFailures,bodyHipVertices,bodyRestOverlap;
    const int HipCoverage=150;
    string bodySourceStatus="No body skin source",bodySkinStatus="Body skin not sampled",bodyFitStatus="";
    bool BodyMeshWanted=>bodyMeshCollision&&bodySurface!=null&&bodyActiveSource!=null;
    // Shrink capsules only while a sampled skin is actually available.
    // The pelvis capsule only shrinks to a core when the skin really covers the hips.
    float PelvisCoreScale=>bodyHipVertices>=HipCoverage?BodyCoreScale:1f;
    float BodyCoreScale=>BodyMeshWanted&&bodyLocal.Length==bodyActiveSource!.Points.Length?Math.Clamp(bodyCoreScale,.5f,1f):1f;

    BodySurfaceSource? CollectBodySkin(int lod,out string status){
        if(lod<0||lod>=liftLods.Length){status="No model loaded";return null;}
        return CollectBodySkinFrom(liftLods[lod],$"LOD{lod}",out status,legGarmentsInModel);
    }
    // 0.5.74: legGarments also takes stockings / tights / boot shafts (whole
    // meshes or faces moved by the leg bones) as body surface.
    bool legGarmentsInModel=>meshSlot==3||meshSlot==4;
    BodySurfaceSource? CollectBodySkinFrom(LiftLod lodData,string name,out string status,bool legGarments=false){
        int lod=lodData.Index;
        // Skin-material meshes, plus leg skin / safety shorts that the automatic
        // split found inside garment meshes (0.5.34).
        var parts=new List<(Vector3[] Points,int[] Indices,GarmentSkinning.Influence[][] Weights,string[] Palette,bool Auxiliary)>();var labels=new List<string>();
        foreach(var m in lodData.Meshes){
            if(m.SkinWeights.Length!=m.Points.Length||m.SkinPalette.Length==0)continue;
            if(m.Role==MeshRole.Body){parts.Add((m.Points,m.Indices,m.SkinWeights,m.SkinPalette,false));labels.Add($"{m.MeshId}");}
            else if(legGarments&&bodyLegGarments&&!m.SelectedFaces.Any(x=>x)&&GarmentSegmentation.LegFaces(m.Indices,m.SkinWeights,m.SkinPalette) is var legFaces&&
                    legFaces.Count(x=>x)>=Math.Max(8,legFaces.Length/4)){
                var idx=new List<int>();var sel=m.SelectedFaces.Length==legFaces.Length?m.SelectedFaces:null;
                for(int f=0;f<legFaces.Length;f++)if(legFaces[f]&&(sel==null||!sel[f]))idx.AddRange(m.Indices.AsSpan(3*f,3).ToArray());
                if(idx.Count>0){parts.Add((m.Points,idx.ToArray(),m.SkinWeights,m.SkinPalette,false));labels.Add($"{m.MeshId}(leg wear)");}
            }
            else if(m.AutoBody.Length==m.Indices.Length/3&&m.AutoBody.Any(x=>x)){
                var idx=new List<int>();
                for(int f=0;f<m.AutoBody.Length;f++)if(m.AutoBody[f]&&!m.SelectedFaces[f])idx.AddRange(m.Indices.AsSpan(3*f,3).ToArray());
                if(idx.Count>0){parts.Add((m.Points,idx.ToArray(),m.SkinWeights,m.SkinPalette,true));labels.Add($"{m.MeshId}(auto)");}
            }
        }
        if(parts.Count==0){status=$"{name}: no skin mesh or auto-detected leg/shorts faces in this model";return null;}
        try{
            var merged=BodySurfaceSource.MergeTagged(parts,$"{name} skin meshes {string.Join(",",labels)}").LowerBody();
            status=$"{merged.Label}: {merged.Points.Length} v / {merged.FaceCount} tri (lower body)";
            return merged;
        }catch(Exception ex){status="Body skin unusable: "+ex.Message;return null;}
    }
    void PrepareBodySurface(LiftMesh garmentMesh){
        bodySurface=null;bodyActiveSource=null;bodyLocal=[];bodyValid=[];bodyWorld=[];bodyFitStatus="";
        string status;
        var source=bodyCaptured;
        if(source!=null)status="Captured: "+source.Label+$" ({source.Points.Length} v / {source.FaceCount} tri)";
        else{
            source=CollectBodySkin(garmentMesh.Lod,out status);
            // 0.5.71: a top carries no leg skin; add the worn legs model's skin.
            if(bodyAutoLegs is {} legs){
                source=source==null?legs:BodySurfaceSource.Combine(source,legs);
                status=(source==legs?"":status+" + ")+"worn legs: "+legs.Label+$" ({legs.Points.Length} v)";
            }
        }
        if(source==null){bodySourceStatus=status+" | capture a Bibo+ body/legs model first";return;}
        try{
            var bodyRest=DeformedBind(source.Points,source.Weights,source.Palette,bodyDeform);
            bodySurface=new BodySurface(bodyRest,source.Indices,source.DominantBones()){InvertNormals=bodyInvertNormals};
            bodySurface.Update(bodyRest,null,.04f);
            bodyActiveSource=source;
            int kosi=Array.IndexOf(source.Palette,"j_kosi");
            bodyHipVertices=kosi<0?0:source.DominantBones().Count(b=>b==kosi);
            if(garment!=null){
                bodySurface.RestOverlap=BodySurface.RestOverlapFor(bodySurface,garment.Rest,bodyBand);
                bodyRestOverlap=bodySurface.RestOverlap.Count(x=>x<0);
            }
            status+=$" | hip (j_kosi) skin vertices {bodyHipVertices}{(bodyHipVertices<HipCoverage?" — hips not covered, pelvis capsule kept full size":"")} | bind-pose overlap {bodyRestOverlap}";
            bodySourceStatus=status+$" | open edges {bodySurface.BoundaryEdges} | outward vote {bodySurface.OrientationScore:F2}{(bodySurface.AutoFlipped?" (winding flipped)":"")}";
        }catch(Exception ex){bodySurface=null;bodySourceStatus="Body surface failed: "+ex.Message;}
    }
    // Same sampled rig and the same rigid pelvis frame as the garment skin.
    void SampleBodySkin(bool sampled,Func<Vector3,Vector3> unpose){
        if(!BodyMeshWanted){bodyLocal=[];bodyValid=[];bodySkinStatus=bodyMeshCollision?bodySourceStatus:"Body surface collision off";return;}
        var source=bodyActiveSource!;
        if(!sampled&&bodyLocal.Length==source.Points.Length)return;
        try{
            if(garmentBoneProbe.SkinReference.Length==0)throw new ArgumentException(garmentBoneProbe.SkinStatus);
            var valid=new bool[source.Points.Length];
            var skinned=GarmentSkinning.SkinTolerant(source.Points,source.Weights,source.Palette,garmentBoneProbe.SkinReference,SkinCurrentForTargets(),valid,out bodyMissingBones,bodyDeform);
            int ok=valid.Count(x=>x);
            if(ok<valid.Length/2)throw new ArgumentException($"only {ok}/{valid.Length} skin vertices have sampled bones");
            bodyLocal=skinned.Select(unpose).ToArray();bodyValid=valid;bodySkinFailures=0;
            bodySkinStatus=$"Body skin: {ok}/{valid.Length} vertices | rig-missing/out-of-range bones {bodyMissingBones}";
        }catch(Exception ex){
            // Hold the last skin through isolated snapshot failures so the pose
            // timeline is not wiped; after ~15 misses drop it and rebase.
            bodySkinFailures++;bodySkinStatus=$"Body skin unavailable ({bodySkinFailures}): "+ex.Message;
            if(bodySkinFailures>15&&bodyLocal.Length>0){bodyLocal=[];bodyValid=[];garmentPoseInterrupted=true;}
        }
    }
    // Called per solver substep with the applied (delayed, interpolated) pose.
    BodySurface? StepBodySurface(){
        if(!BodyMeshWanted)return null;
        var local=garmentAppliedPose?.Body??(bodyLocal.Length>0?bodyLocal:null);
        var valid=garmentAppliedPose?.BodyValid??(bodyValid.Length>0?bodyValid:null);
        var surface=bodySurface!;
        if(local==null||local.Length!=surface.VertexCount)return null;
        if(bodyWorld.Length!=local.Length)bodyWorld=new Vector3[local.Length];
        for(int k=0;k<local.Length;k++)bodyWorld[k]=Cloth.World(local[k],garmentOrigin,garmentRotation);
        surface.InvertNormals=bodyInvertNormals;surface.UntrapEnabled=bodyUntrap;
        surface.Update(bodyWorld,valid!=null&&valid.Length==local.Length?valid:null,Math.Clamp(bodyBand+.015f,.02f,.1f));
        if(bodySdf!=null&&bodySdf.VertexCount==bodyWorld.Length){
            try{bodySdf.Update(bodyWorld,valid!=null&&valid.Length==local.Length?valid:null);bodySdfLive=true;}catch(ArgumentException){bodySdfLive=false;}
        }else bodySdfLive=false;
        return surface;
    }
    void FitCapsulesToBody(){
        var source=bodyActiveSource;
        if(source==null||bodyLocal.Length!=source.Points.Length||garmentLocalCapsules.Length!=5){bodyFitStatus="Need a sampled body skin and live leg capsules";return;}
        var dominant=source.DominantBones();
        IEnumerable<int> Ids(params string[] names){
            var set=names.Select(n=>Array.IndexOf(source.Palette,n)).Where(i=>i>=0).ToHashSet();
            return Enumerable.Range(0,dominant.Length).Where(i=>bodyValid.Length==dominant.Length&&bodyValid[i]&&set.Contains(dominant[i]));
        }
        var shift=new Vector3(0,garmentColliderOffset,0);
        float Fit(int capsule,params string[] names){var c=garmentLocalCapsules[capsule];return BodySurface.FitRadius(bodyLocal,Ids(names),c with{A=c.A-shift,B=c.B-shift});}
        float Pair(float a,float b)=>float.IsFinite(a)&&float.IsFinite(b)?(a+b)*.5f:float.IsFinite(a)?a:b;
        float pelvis=Fit(0,"j_kosi");
        float thigh=Pair(Fit(1,"j_asi_a_l"),Fit(2,"j_asi_a_r"));
        float calf=Pair(Fit(3,"j_asi_c_l","j_asi_d_l"),Fit(4,"j_asi_c_r","j_asi_d_r"));
        if(float.IsFinite(pelvis))garmentPelvis=Math.Clamp(pelvis,.035f,.16f);
        if(float.IsFinite(thigh))garmentThigh=Math.Clamp(thigh,.035f,.13f);
        if(float.IsFinite(calf))garmentCalf=Math.Clamp(calf,.025f,.09f);
        static string Mm(float v)=>float.IsFinite(v)?$"{v*1000:F0} mm":"n/a";
        bodyFitStatus=$"Fitted from skin: pelvis {Mm(pelvis)}, thigh {Mm(thigh)}, calf {Mm(calf)} (capsule core uses ×{BodyCoreScale:F2})";
    }
    // Before a garment exists: pick the body source (e.g. load the Bibo+ legs
    // model, capture, then load the garment model).
    void DrawBodySourceCapture(){
        if(!ImGui.CollapsingHeader(T("身體碰撞來源（Bibo+ 體表）","Body collision source (Bibo+ skin)")))return;
        ImGui.TextWrapped(T("預設使用衣物模型內的皮膚 Mesh。若衣物沒有包含大腿或臀部皮膚，先載入你正在使用的 Bibo+ 身體／腿部模型，按下擷取，再載入衣物模型。",
            "By default the skin meshes inside the garment model are used. If the garment omits thighs or hips, load your active Bibo+ body/legs model, capture it, then load the garment model."));
        if(ImGui.Button(T("擷取目前模型的皮膚作為身體來源","Capture this model's skin as body source"))){
            bodyCaptured=CollectBodySkinFrom(liftLods[liftLod],$"LOD{liftLod}",out var status,true);bodyCapturedRace=MdlRace(ModelPathNow);ResetRacialDeform();
            bodySourceStatus=bodyCaptured==null?status:"Captured: "+status;
            if(garmentSource!=null)PrepareBodySurface(garmentSource);
        }
        if(bodyCaptured!=null){
            ImGui.SameLine();
            if(ImGui.Button(T("清除擷取，改用衣物內皮膚","Clear capture; use garment skin"))){bodyCaptured=null;if(garmentSource!=null)PrepareBodySurface(garmentSource);else bodySourceStatus="Capture cleared";}
        }
        ImGui.TextWrapped(bodySourceStatus);
    }
    void DrawBodySurfaceControls(GarmentXpbd g){
        if(!ImGui.CollapsingHeader(T("實際身體表面碰撞（Bibo+）","Actual body skin collision (Bibo+)")))return;
        DrawBodySourceCaptureInline();
        if(ImGui.Checkbox(T("使用實際體表碰撞","Collide with actual body skin"),ref bodyMeshCollision))ResetPoseSync();
        ImGui.TextWrapped(T("需要：動作來源＝角色根節點、開啟身體碰撞與實際腿部骨骼。膠囊縮小為內核，只接住穿得太深的粒子；可見表面由實際皮膚決定。",
            "Requires live root motion, body collision and live leg bones. Capsules shrink to an inner core that only catches deep penetrations; the visible contact surface is the actual skin."));
        ImGui.SliderFloat(T("表面接觸厚度帶 (m)（0.5.61 預設 0.05）","Skin contact band (m) (0.5.61 default 0.05)"),ref bodyBand,.01f,.08f,"%.3f");
        ImGui.SliderFloat(T("單次表面修正上限 (m)","Skin correction per iteration (m)"),ref bodyLimit,.005f,.04f,"%.3f");
        ImGui.SliderFloat(T("膠囊內核比例","Capsule core scale"),ref bodyCoreScale,.5f,1f,"%.2f");
        bodyBand=Math.Clamp(bodyBand,.01f,.08f);bodyLimit=Math.Clamp(bodyLimit,.005f,.04f);bodyCoreScale=Math.Clamp(bodyCoreScale,.5f,1f);
        ImGui.Checkbox(T("反轉皮膚法線（裙子被吸進腿裡時試試）","Invert skin normals (try if cloth is pulled into the leg)"),ref bodyInvertNormals);
        if(ImGui.Button(T("依實際體表擬合膠囊半徑","Fit capsule radii to actual skin")))FitCapsulesToBody();
        if(bodyFitStatus.Length>0)ImGui.TextWrapped(bodyFitStatus);
        ImGui.Checkbox(T("顯示身體碰撞表面（藍色）","Show body skin collider (blue)"),ref bodyShowSurface);
        ImGui.TextWrapped(bodySkinStatus);
        if(bodySurface is {} s&&BodyMeshWanted&&garmentRun)
            ImGui.TextWrapped($"Skin faces {s.ActiveFaces}/{s.FaceCount} | particles near skin {s.CandidateParticles} | skin projections {g.BodySurfaceContacts} | residual inside {g.BodySurfaceResidual} ({g.BodySurfaceDepth*1000:F1} mm) | max step {s.MaxCorrection*1000:F1} mm");
    }
    void DrawBodySourceCaptureInline(){
        ImGui.TextWrapped(bodySourceStatus);
        if(ImGui.Button(T("重新建立身體表面","Rebuild body surface"))&&garmentSource!=null){PrepareBodySurface(garmentSource);ResetPoseSync();}
    }
    Vector3[]? DisplayBodyLocal(){
        var local=garmentAppliedPose?.Body??(bodyLocal.Length>0?bodyLocal:null);
        return BodyMeshWanted&&bodyShowSurface&&local!=null&&local.Length==bodySurface!.VertexCount?local:null;
    }
    void DrawBodySurfacePreview(Func<Vector3,Vector2> project){
        var local=DisplayBodyLocal();if(local==null)return;
        var s=bodySurface!;var dl=ImGui.GetWindowDrawList();
        var screen=local.Select(project).ToArray();
        int faces=s.FaceCount,step=Math.Max(1,(faces+1499)/1500);
        for(int f=0;f<faces;f+=step){
            int a=s.Indices[3*f],b=s.Indices[3*f+1],c=s.Indices[3*f+2];
            if(bodyValid.Length==local.Length&&(!bodyValid[a]||!bodyValid[b]||!bodyValid[c]))continue;
            dl.AddLine(screen[a],screen[b],0x66E0A060u,1);dl.AddLine(screen[b],screen[c],0x66E0A060u,1);dl.AddLine(screen[c],screen[a],0x66E0A060u,1);
        }
    }
    void DrawBodySurfaceWorld(Matrix4x4 toWorld,GarmentPoseTimeline.Pose pose){
        if(!BodyMeshWanted||!bodyShowSurface||pose.Body is not {} local||local.Length!=bodySurface!.VertexCount)return;
        var s=bodySurface;var drawList=ImGui.GetBackgroundDrawList(ImGui.GetMainViewport());
        var screen=new Vector2[local.Length];var state=new byte[local.Length];
        bool Project(int v){
            if(state[v]==0){
                var world=Vector3.Transform(local[v],toWorld);
                bool ok=(pose.BodyValid==null||pose.BodyValid[v])&&float.IsFinite(world.LengthSquared())&&gameGui.WorldToScreen(world,out screen[v]);
                state[v]=(byte)(ok?1:2);
            }
            return state[v]==1;
        }
        int faces=s.FaceCount,step=Math.Max(1,(faces+999)/1000),drawn=0;
        for(int f=0;f<faces;f+=step){
            int a=s.Indices[3*f],b=s.Indices[3*f+1],c=s.Indices[3*f+2];
            if(!Project(a)||!Project(b)||!Project(c))continue;
            drawList.AddTriangle(screen[a],screen[b],screen[c],0x80E0A060u,1);drawn++;
        }
        ImGui.TextWrapped(T($"藍線為身體碰撞表面（{drawn} 個三角面）；應與角色實際大腿、臀部重合。",$"Blue: body skin collider ({drawn} triangles); should coincide with the actor's real thighs and hips."));
    }
}
