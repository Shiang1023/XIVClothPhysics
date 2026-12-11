using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;

// 0.5.48: the game reshapes equipment made for another race (a c0201 skirt
// on an Au Ra c1401) with human.pbd before skinning. The CPU skin now does
// the same, so the green wireframe, the physics targets and the GPU write
// line up with the real skirt.
public sealed partial class Plugin {
    RacialDeformer? racialPbd;
    // 0.5.54: back on by default. Off, a vanilla skirt (mixed j_kosi and
    // unlisted skirt-bone weights) gets a crumpled rest shape, which the game
    // clearly does not show; the 0.5.51 shrink came from the undeformed rest.
    bool racialDeform=true,racialInheritParent=true;
    int garmentModelRace,bodyCapturedRace,racialActorRace,racialModelOverride;
    Dictionary<string,Matrix4x4>? garmentDeform,bodyDeform;
    string racialStatus="",racialKey="";
    string ModelPathNow=>loadedPath.Length>0?loadedPath:mdlPath;
    static int MdlRace(string path){
        if(string.IsNullOrEmpty(path))return 0;
        var m=Regex.Match(Path.GetFileName(path.Replace('\\','/')),@"c(\d{4})[a-z]\d{4}");
        if(!m.Success)m=Regex.Match(path,@"[/\\]c(\d{4})[/\\]");
        return m.Success?int.Parse(m.Groups[1].Value):0;
    }
    void ResetRacialDeform(){racialKey="";garmentDeform=null;bodyDeform=null;}
    // 0.5.53: the solver's rest shape (edge lengths, bending) must be the
    // deformed one too; with the c0201 shape the cloth was too small around
    // the wider c1401 hips and pulled the skirt inward.
    Dictionary<string,Matrix4x4>? garmentRestDeform;
    bool racialRest=true;
    Vector3[] DeformedBind(Vector3[] points,GarmentSkinning.Influence[][] weights,string[] palette,Dictionary<string,Matrix4x4>? deform){
        var reference=garmentBoneProbe.SkinReference;
        if(!racialRest||deform==null||reference.Length==0||weights.Length!=points.Length)return points;
        try{return RacialDeformer.KeepCoincident(points,GarmentSkinning.Skin(points,weights,palette,reference,reference,deform));}catch(ArgumentException){return points;}
    }
    Vector3[] GarmentRestPoints(LiftMesh mesh)=>DeformedBind(mesh.Points,mesh.SkinWeights,mesh.SkinPalette,garmentDeform);
    void RebuildGarmentRest(LiftMesh mesh){
        garmentRestDeform=garmentDeform;
        try{
            var weightPins=garmentWeightPins&&mesh.SkinWeights.Length==mesh.Points.Length?SkirtFit.WeightPins(mesh.SkinPalette,mesh.SkinWeights):null;
            var feel=garment?.Feel;
            garment=new GarmentXpbd(GarmentRestPoints(mesh),mesh.Indices,mesh.VertexMask(),garmentAnchor,garmentWeld,weightPins);
            if(feel!=null)garment.Feel=feel;
            PrepareBodySurface(mesh);RestartGarment(true);garmentPoseInterrupted=true;
        }catch(Exception ex){garmentStatus="Rest rebuild failed: "+ex.Message;}
    }
    // Cheap when nothing changed; called before every garment/body skin.
    void RefreshRacialDeform(){
        var reference=garmentBoneProbe.SkinReference;
        racialActorRace=GarmentSourceAddress() is {} a?SkeletonProbe.ActorRace(a):0;
        int model=racialModelOverride>0?racialModelOverride:garmentModelRace;
        int body=bodyCaptured!=null?bodyCapturedRace:model;
        if(!racialDeform){
            if(racialKey!="off"){racialKey="off";garmentDeform=null;bodyDeform=null;}
            racialStatus=T("種族體型修正已關閉","Racial deformation off");return;
        }
        // A pose reset clears the sampled rig for a moment: keep the last
        // result instead of dropping it (each change rebuilds the solver).
        if(reference.Length==0||racialActorRace==0||model==0){
            if(garmentDeform==null&&racialKey.Length==0)racialStatus=T($"等待資料：角色 c{racialActorRace:D4}｜模型 c{model:D4}（路徑讀不到種族時可手動填）",$"Waiting: actor c{racialActorRace:D4} | model c{model:D4} (enter the model race if the path has none)");
            return;
        }
        string key=$"{racialInheritParent}|{racialActorRace}|{model}|{body}";
        if(key==racialKey)return;
        racialKey=key;garmentDeform=null;bodyDeform=null;
        try{
            racialPbd??=RacialDeformer.Parse(data.GetFile("chara/xls/boneDeformer/human.pbd")?.Data??throw new InvalidOperationException("human.pbd not found"));
            var names=reference.Select(b=>b.Name).ToArray();
            string? Parent(string name){int i=Array.FindIndex(reference,b=>b.Name==name);return i>=0&&reference[i].Parent>=0&&reference[i].Parent<reference.Length?reference[reference[i].Parent].Name:null;}
            garmentDeform=racialPbd.Compose(model,racialActorRace,names,Parent,out var garmentText,racialInheritParent);
            string bodyText;
            if(body==model){bodyDeform=garmentDeform;bodyText=T("身體同衣物","body: same as garment");}
            else{bodyDeform=racialPbd.Compose(body,racialActorRace,names,Parent,out bodyText,racialInheritParent);bodyText=T("身體：","body: ")+bodyText;}
            racialStatus=T("衣物：","garment: ")+garmentText+" | "+bodyText;
        }catch(Exception ex){racialStatus=T("種族體型修正失敗：","Racial deformation failed: ")+ex.GetBaseException().Message;racialPbd=null;}
    }
    void DrawRacialDeformControls(){
        if(ImGui.Checkbox(T("種族體型修正（0.5.48）：衣物模型的種族和角色不同時，照遊戲的方式變形（Au Ra 穿 c0201 裙子等）","Racial deformation (0.5.48): reshape a garment made for another race the way the game does (e.g. an Au Ra wearing a c0201 skirt)"),ref racialDeform)){
            ResetRacialDeform();RestartGarment(true);garmentPoseInterrupted=true;
        }
        RefreshRacialDeform();
        if(racialStatus.Length>0)ImGui.TextWrapped(racialStatus);
        if(racialDeform&&ImGui.Checkbox(T("修正表沒列出的骨骼（例如裙骨）沿用父骨骼的修正（0.5.54 起預設開啟）","Bones the deformer does not list (e.g. skirt bones) use their parent's matrix (0.5.49, toggle to compare)"),ref racialInheritParent))
            {ResetRacialDeform();RestartGarment(true);garmentPoseInterrupted=true;}
        if(racialDeform&&ImGui.Checkbox(T("物理的原始形狀也套用修正（0.5.55 修正接縫裂開）","Apply it to the solver's rest shape too (0.5.53, stops a too-small cloth pulling the skirt in)"),ref racialRest))garmentRestDeform=new();
        if(racialDeform&&ImGui.InputInt(T("模型種族代碼（0＝依路徑自動，例如 201）","Model race code (0 = from path, e.g. 201)"),ref racialModelOverride))
            {racialModelOverride=Math.Clamp(racialModelOverride,0,9999);ResetRacialDeform();RestartGarment(true);garmentPoseInterrupted=true;}
    }
}
