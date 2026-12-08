using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;

// 0.5.36: load the garment the selected actor is actually wearing, through
// Penumbra's resolved resources, instead of typing a PMP path. Read-only IPC,
// run from the framework update like the C2 research sampler.
public sealed partial class Plugin {
    bool wornDetectRequested;
    string wornDetectStatus="";

    void DrawWornDetect(){
        // In GPose the actor must be chosen before detecting (same selector as the physics panel).
        if(client.IsGPosing){ImGui.PushID("WornActor");DrawGarmentActorSelection();ImGui.PopID();}
        if(ImGui.Button(T("自動偵測角色身上的衣服（經由 Penumbra）","Detect the garment the actor is wearing (via Penumbra)")))wornDetectRequested=true;
        ImGui.TextWrapped(wornDetectStatus.Length>0?wornDetectStatus:
            T("會讀取選定角色（GPose 中為選定的 GPose 角色）目前實際使用的上衣與下身模型，自動挑出有裙骨的那件並選好布料。",
              "Reads the top and legs models the selected actor actually uses (the chosen GPose actor in GPose), picks the one with skirt bones and selects its cloth."));
    }
    // Game path the actor wears in a slot -> actual file Penumbra serves
    // (a mod file on disk, or a game path such as a race fallback).
    (string GamePath,string Actual)? WornModel(Dictionary<string,HashSet<string>> resources,nint address,int slot){
        var vanilla=SkeletonProbe.VanillaEquipmentPath(address,slot,out _);
        if(vanilla==null)return null;
        // chara/equipment/e0123/model/c1801e0123_dwn.mdl -> folder + item suffix
        int cut=vanilla.LastIndexOf('/');
        string folder=vanilla[..(cut+1)],item=vanilla[(cut+6)..];   // "e0123_dwn.mdl"
        foreach(var (actual,games) in resources){
            if(games==null)continue;
            foreach(var game in games){
                var g=game.Replace('\\','/');
                if(g.StartsWith(folder,StringComparison.OrdinalIgnoreCase)&&g.EndsWith(item,StringComparison.OrdinalIgnoreCase))return (g.ToLowerInvariant(),actual);
            }
        }
        return (vanilla,vanilla);   // nothing reported: fall back to the vanilla file
    }
    bool LoadWorn(string gamePath,string actual){
        if(RenderSourceEvidence.IsLocalMdl(actual)){
            if(new DriveInfo(Path.GetPathRoot(actual)!).DriveType!=DriveType.Fixed)throw new InvalidOperationException("Mod file is not on a fixed drive");
            using var fs=new FileStream(actual,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(fs.Length<1||fs.Length>LocalModelArchive.MaxMdlBytes)throw new InvalidOperationException("MDL size limit");
            var bytes=new byte[checked((int)fs.Length)];fs.ReadExactly(bytes);
            LoadLocalModel(bytes,gamePath,"Penumbra: "+Path.GetFileName(actual));
        }else{
            mdlPath=actual.Replace('\\','/').ToLowerInvariant();LoadMesh();
        }
        return liftLods.Length>0;
    }
    int LoadedClothFaces()=>liftLods.Length==0?0:liftLods[0].Meshes.Max(m=>m.SelectedFaceCount);
    void DetectWornGarment(){
        wornDetectRequested=false;
        try{
            if(ResolveGarmentActor() is not {} actor)throw new InvalidOperationException(client.IsGPosing?"請先在下方選擇 GPose 角色":"找不到角色");
            if(actor.Key.Index<0||actor.Key.Index>ushort.MaxValue)throw new InvalidOperationException("Actor index unavailable");
            var version=pi.GetIpcSubscriber<(int,int)>("Penumbra.ApiVersion.V5").InvokeFunc();
            if(version.Item1!=5)throw new InvalidOperationException("Unsupported Penumbra API");
            var tree=pi.GetIpcSubscriber<ushort[],Dictionary<string,HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5");
            var dict=tree.InvokeFunc(new[]{(ushort)actor.Key.Index});
            if(dict==null||dict.Length!=1||dict[0]==null)throw new InvalidOperationException("Penumbra did not report this actor's resources");
            var results=new List<(int Slot,string Game,string Actual,int Cloth)>();var notes=new List<string>();
            foreach(int slot in new[]{3,1}){   // legs first, then top (dresses)
                if(WornModel(dict[0]!,actor.Key.Address,slot) is not {} worn)continue;
                try{
                    if(!LoadWorn(worn.GamePath,worn.Actual)){notes.Add($"{SlotName(slot)}: load failed");continue;}
                    int cloth=LoadedClothFaces();results.Add((slot,worn.GamePath,worn.Actual,cloth));
                    notes.Add($"{SlotName(slot)}: {cloth} cloth faces ({(RenderSourceEvidence.IsLocalMdl(worn.Actual)?"mod":"game")})");
                }catch(Exception ex){notes.Add($"{SlotName(slot)}: {ex.Message}");}
            }
            var best=results.Where(r=>r.Cloth>0).OrderByDescending(r=>r.Cloth).FirstOrDefault();
            if(best.Cloth==0){wornDetectStatus=T("找不到有裙骨權重的上衣或下身：","No top or legs with skirt-bone weights: ")+string.Join(" | ",notes);return;}
            if(results.Count==0||results[^1].Slot!=best.Slot)LoadWorn(best.Game,best.Actual);
            meshSlot=best.Slot;
            wornDetectStatus=T($"已載入 {SlotName(best.Slot)}（{best.Game}）並自動選好布料。確認選取後按「確認選取的布料，啟動物理」。",
                $"Loaded {SlotName(best.Slot)} ({best.Game}) with cloth preselected. Check it, then press start.")+" | "+string.Join(" | ",notes);
        }catch(Exception ex){wornDetectStatus=T("偵測失敗：","Detection failed: ")+ex.GetBaseException().Message;}
    }
    static string SlotName(int slot)=>slot switch{0=>"Head",1=>"Top",2=>"Hands",3=>"Legs",_=>"Feet"};
}
