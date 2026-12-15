using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
namespace XIVClothPhysics;

// 0.5.71: for a top (coat tails, long hems) the leg skin lives in the separate
// legs model, so the top alone gives no thighs to collide with. The model the
// actor actually wears in the legs slot is read through Penumbra and its skin
// is added to the body collision source automatically.
public sealed partial class Plugin {
    BodySurfaceSource? bodyAutoLegs;int bodyAutoLegsRace;
    bool bodyAutoLegsEnabled=true,autoLegsRequested;string autoLegsStatus="";
    void RequestAutoLegs(){
        if(bodyAutoLegsEnabled&&meshSlot!=3&&bodyCaptured==null)autoLegsRequested=true;
        else if(bodyAutoLegs!=null){bodyAutoLegs=null;autoLegsStatus="";}
    }
    MdlFile ReadModel(string actual){
        if(RenderSourceEvidence.IsLocalMdl(actual)){
            if(new DriveInfo(Path.GetPathRoot(actual)!).DriveType!=DriveType.Fixed)throw new InvalidOperationException("Mod file is not on a fixed drive");
            using var fs=new FileStream(actual,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(fs.Length<1||fs.Length>LocalModelArchive.MaxMdlBytes)throw new InvalidOperationException("MDL size limit");
            var bytes=new byte[checked((int)fs.Length)];fs.ReadExactly(bytes);
            LocalModelArchive.Preflight(bytes);
            string temp=Path.Combine(Path.GetTempPath(),"xivcloth-"+Guid.NewGuid().ToString("N")+".mdl");
            try{
                using(var w=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))w.Write(bytes);
                return data.GameData.GetFileFromDisk<LocalPreviewMdlFile>(temp)??throw new InvalidOperationException("Model could not be read");
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        return data.GetFile<LocalPreviewMdlFile>(actual.Replace('\\','/').ToLowerInvariant())??throw new InvalidOperationException("Game model not found: "+actual);
    }
    // Framework thread (Penumbra IPC), like the worn-garment detection.
    void ProcessAutoLegs(){
        if(!autoLegsRequested)return;
        autoLegsRequested=false;
        try{
            if(ResolveGarmentActor() is not {} actor)throw new InvalidOperationException("No actor");
            var version=pi.GetIpcSubscriber<(int,int)>("Penumbra.ApiVersion.V5").InvokeFunc();
            if(version.Item1!=5)throw new InvalidOperationException("Unsupported Penumbra API");
            var dict=pi.GetIpcSubscriber<ushort[],Dictionary<string,HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5").InvokeFunc(new[]{(ushort)actor.Key.Index});
            if(dict==null||dict.Length!=1||dict[0]==null)throw new InvalidOperationException("Penumbra did not report this actor's resources");
            if(WornModel(dict[0]!,actor.Key.Address,3) is not {} worn)throw new InvalidOperationException("No legs model worn");
            var lods=BuildLiftLods(ReadModel(worn.Actual),out _);
            if(lods.Count==0)throw new InvalidOperationException("Legs model has no usable mesh");
            // Leg skin sewn into a garment mesh (vanilla) is found the same way as for skirts.
            foreach(var m in lods[0].Meshes)if(m.Role!=MeshRole.Body&&m.SkinWeights.Length==m.Points.Length)AutoSegment(m,false);
            var skin=CollectBodySkinFrom(lods[0],"Legs",out var status);
            if(skin==null){
                // Trousers with no visible skin: they hug the legs, so the trousers
                // themselves stand in for the leg surface.
                var parts=lods[0].Meshes.Where(m=>m.SkinWeights.Length==m.Points.Length&&m.SkinPalette.Length>0)
                    .Select(m=>(m.Points,m.Indices,m.SkinWeights,m.SkinPalette,true)).ToList();
                if(parts.Count>0)try{
                    skin=BodySurfaceSource.MergeTagged(parts,"Legs garment as leg surface").LowerBody();
                    status=$"{skin.Label}: {skin.Points.Length} v / {skin.FaceCount} tri";
                }catch(Exception ex){status+=" | "+ex.Message;skin=null;}
            }
            bodyAutoLegs=skin;bodyAutoLegsRace=MdlRace(worn.Actual);if(bodyAutoLegsRace==0)bodyAutoLegsRace=MdlRace(worn.GamePath);
            autoLegsStatus=skin==null?T("腿部模型沒有皮膚：","Legs model has no skin: ")+status:T($"已加入腿部皮膚（{worn.GamePath}）：",$"Added leg skin ({worn.GamePath}): ")+status;
            ResetRacialDeform();
            if(garmentSource!=null){PrepareBodySurface(garmentSource);ResetPoseSync();}
        }catch(Exception ex){bodyAutoLegs=null;autoLegsStatus=T("無法自動加入腿部皮膚：","Could not add the leg skin: ")+ex.GetBaseException().Message;}
    }
}
