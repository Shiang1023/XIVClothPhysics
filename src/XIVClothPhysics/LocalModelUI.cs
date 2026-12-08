using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
using System.IO.Compression;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    string localArchivePath="",localGamePath="",localStatus="No local model selected",localLabel="";
    LocalMdlChoice[] localChoices=[];
    MdlFile? loadedLocalModel;
    string localArchiveSnapshot="";
    void ResetLocalModel(){loadedLocalModel=null;localLabel="";}
    static string LocalInput(string value)=>Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
    static FileStream OpenLocalArchive(string path){
        var f=new FileInfo(path);
        if(!f.Exists||f.Length<1||f.Length>512L*1024*1024)throw new ArgumentException("PMP missing or exceeds 512 MiB");
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
    }
    void DrawLocalModel(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("B7.3 本機 PMP / MDL 匯入","B7.3 local PMP / MDL import"));
        ImGui.TextWrapped(T("僅讀取你手動指定的本機檔案，不會套用 Penumbra 選項或上傳。PMP 列出每個明確的模型替換；不推斷目前生效選項。","Only reads a local file you choose; no Penumbra changes or upload. Lists explicit model replacements, not active option resolution."));
        if(localArchivePath.Length==0&&config.LastPmpPath.Length>0)localArchivePath=config.LastPmpPath;
        if(ImGui.InputText(T("本機檔案路徑","Local file path"),ref localArchivePath,1024)){localChoices=[];localArchiveSnapshot="";}
        if(ImGui.Button(T("讀取 PMP 選項","Scan PMP options"))){
            localChoices=[];localArchiveSnapshot="";
            try{
                var path=LocalInput(localArchivePath);using var stream=OpenLocalArchive(path);using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
                localChoices=LocalModelArchive.Scan(zip);localArchiveSnapshot=path;
                if(config.LastPmpPath!=localArchivePath){config.LastPmpPath=localArchivePath;pi.SavePluginConfig(config);}
                localStatus=$"{localChoices.Length} explicit equipment MDL mappings. Options without replacement are not listed; use vanilla preview for those.";
            }catch(Exception ex){localStatus="PMP scan failed: "+ex.Message;}
        }
        for(int i=0;i<localChoices.Length;i++){
            var c=localChoices[i];ImGui.PushID(i);
            ImGui.TextWrapped(c.Group+" / "+c.Option+" | "+c.GamePath);
            if(ImGui.Button(T("載入此模型","Load this model"))){
                try{
                    using var stream=OpenLocalArchive(localArchiveSnapshot);using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
                    LoadLocalModel(LocalModelArchive.ReadModel(zip,c),c.GamePath,c.Group+" / "+c.Option);
                }catch(Exception ex){localStatus="PMP load failed: "+ex.GetType().Name+": "+ex.Message;}
            }
            ImGui.PopID();
        }
        ImGui.InputText(T("MDL 對應遊戲路徑","MDL target game path"),ref localGamePath,256);
        if(ImGui.Button(T("直接載入 MDL","Load raw MDL"))){
            try{
                string path=LocalInput(localArchivePath),target=localGamePath.Trim().ToLowerInvariant();
                if(!MeshResourceEvidence.IsVanillaEquipmentPath(target))throw new ArgumentException("Enter the target equipment MDL game path");
                using var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(fs.Length<1||fs.Length>LocalModelArchive.MaxMdlBytes)throw new ArgumentException("MDL size limit");
                var bytes=new byte[checked((int)fs.Length)];fs.ReadExactly(bytes);
                LoadLocalModel(bytes,target,"Local MDL");
            }catch(Exception ex){localStatus="MDL load failed: "+ex.GetType().Name+": "+ex.Message;}
        }
        ImGui.TextWrapped(localStatus);
    }
    void LoadLocalModel(byte[] bytes,string target,string label){
        LocalModelArchive.Preflight(bytes);
        // Lumina's supported disk loader; only a unique temporary file, no archive paths are extracted.
        string temp=Path.Combine(Path.GetTempPath(),"xivcloth-"+Guid.NewGuid().ToString("N")+".mdl");
        MdlFile file;
        try{
            using(var fs=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))fs.Write(bytes);
            file=data.GameData.GetFileFromDisk<LocalPreviewMdlFile>(temp);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        if(file==null||!file.Data.AsSpan().SequenceEqual(bytes))throw new InvalidOperationException("Lumina source bytes mismatch");
        ResetLiftRegions();ResetLocalModel();meshParts=[];meshSelection=-1;loadedPath="";meshCandidates=[];searchedPath=target;mdlPath=target;loadedAlternative=false;
        // Match the equipment slot to the explicit replacement path.
        meshSlot=target.EndsWith("_met.mdl")?0:target.EndsWith("_top.mdl")?1:target.EndsWith("_glv.mdl")?2:target.EndsWith("_dwn.mdl")?3:4;
        resourceSample=null;resourceStatus="Local model loaded; sample equipped resource separately";prefixStatus="Not compared";
        PopulateMeshPreview(file,target,false);
        loadedLocalModel=file;localLabel=label;
        localStatus=$"Loaded {label} | MDL V{file.FileHeader.Version&0xFF} | {file.FileHeader.LodCount} LOD(s) | SHA256 {DrawCorrelation.IndexFingerprint(bytes)}";
    }
    static string WeightDetails(MdlFile file,int lod,int id){
        try{
            var m=file.Meshes[id];var h=file.FileHeader;
            var d=file.VertexDeclarations[id].VertexElements;
            var w=d.Where(e=>e.Usage==1&&e.UsageIndex==0).ToArray();var i=d.Where(e=>e.Usage==2&&e.UsageIndex==0).ToArray();
            if(w.Length!=1||i.Length!=1||w[0].Type!=8||i[0].Type!=5||m.BoneTableIndex>=file.BoneTables.Length)return "Blend weights: unsupported declaration/palette";
            var a=w[0];var b=i[0];
            if(a.Stream>=m.VertexStreamCount||b.Stream>=m.VertexStreamCount||a.Stream>=m.VertexBufferStride.Length||b.Stream>=m.VertexBufferStride.Length||
               a.Stream>=m.VertexBufferOffset.Length||b.Stream>=m.VertexBufferOffset.Length||
               a.Offset+4>m.VertexBufferStride[a.Stream]||b.Offset+4>m.VertexBufferStride[b.Stream])return "Blend weights: invalid streams";
            var palette=file.BoneTables[m.BoneTableIndex];int n=Math.Min((int)palette.BoneCount,palette.BoneIndex.Length);
            var vb=file.Data.AsSpan(checked((int)h.VertexOffset[lod]),checked((int)h.VertexBufferSize[lod]));
            var weights=VertexWeightEvidence.Summarize(vb,m.VertexCount,(long)m.VertexBufferOffset[a.Stream]+a.Offset,m.VertexBufferStride[a.Stream],
                (long)m.VertexBufferOffset[b.Stream]+b.Offset,m.VertexBufferStride[b.Stream],n);
            return "Blend weights (mean influence across mesh): "+string.Join(", ",weights.OrderByDescending(x=>x.Value.Weight).Take(12).Select(x=>{
                int bone=palette.BoneIndex[x.Key];string name=bone<file.BoneNameOffsets.Length?MeshClassification.ReadString(file.Strings,file.BoneNameOffsets[bone]):"?";
                return $"{name}: {100*x.Value.Weight/m.VertexCount:F1}% ({x.Value.Count} v)";
            }));
        }catch(Exception ex){return "Blend weights unavailable: "+ex.Message;}
    }
}
