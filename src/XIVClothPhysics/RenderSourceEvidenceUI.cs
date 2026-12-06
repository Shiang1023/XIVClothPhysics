using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
using System.Security.Cryptography;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    bool c2Requested;
    string c2Status="Not sampled";
    string[] c2Lines=[];
    // Run on framework update, not on the render UI callback. No IPC subscriptions,
    // no writes to Penumbra, no redraw or native calls.
    void SampleC2(){
        c2Requested=false;c2Lines=[];c2Status="Sampling";
        try{
            string path=loadedPath;
            var actor=ResolveGarmentActor();
            if(actor==null||!MeshResourceEvidence.IsVanillaEquipmentPath(path))throw new InvalidOperationException("Select actor and load equipment MDL");
            var a=actor.Value;
            if(a.Key.Index<0||a.Key.Index>ushort.MaxValue)throw new InvalidOperationException("Actor index unavailable");
            var file=loadedLocalModel??data.GetFile<MdlFile>(path);
            if(file==null||file.Data.Length==0||file.Data.Length>64*1024*1024)throw new InvalidOperationException("Preview MDL unavailable");
            var version=pi.GetIpcSubscriber<(int,int)>("Penumbra.ApiVersion.V5").InvokeFunc();
            if(version.Item1!=5)throw new InvalidOperationException("Unsupported Penumbra API major");
            var resolve=pi.GetIpcSubscriber<string,int,string>("Penumbra.ResolveGameObjectPath");
            var tree=pi.GetIpcSubscriber<ushort[],Dictionary<string,HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5");
            string resolved=resolve.InvokeFunc(path,a.Key.Index);
            if(string.IsNullOrWhiteSpace(resolved))throw new InvalidOperationException("No resolved path");
            var dict=tree.InvokeFunc(new[]{(ushort)a.Key.Index});
            if(dict==null||dict.Length!=1||dict[0]==null)throw new InvalidOperationException("Actor resource paths unavailable");
            var actual=RenderSourceEvidence.FindActualPaths(dict[0]!,path);
            var lines=new List<string>{$"Penumbra IPC {version.Item1}.{version.Item2} | actor table slot {a.Key.Index}",
                $"Preview: {path} | {(loadedLocalModel!=null?"local MDL":"vanilla MDL")}",
                $"Resolved path kind: {(RenderSourceEvidence.IsLocalMdl(resolved)?"local MDL":MeshResourceEvidence.IsVanillaEquipmentPath(resolved)?"game MDL":"other/unsupported")}",
                $"Loaded resource path matches: {actual.Length} | collection agrees: {actual.Length==1&&RenderSourceEvidence.SamePath(resolved,actual[0])}"};
            bool? fileEqual=null;int? prefixEqual=null;
            // Only compare a uniquely reported, currently resolved file, not arbitrary
            // returned paths. Limit size; reject UNC/device paths and nonfixed drives.
            if(actual.Length==1&&RenderSourceEvidence.SamePath(resolved,actual[0])){
                if(RenderSourceEvidence.IsLocalMdl(resolved)&&new DriveInfo(Path.GetPathRoot(resolved)!).DriveType==DriveType.Fixed){
                    using var fs=new FileStream(resolved,FileMode.Open,FileAccess.Read,FileShare.Read);
                    if(fs.Length>0&&fs.Length<=64L*1024*1024){
                        fileEqual=fs.Length==file.Data.Length&&SHA256.HashData(fs).AsSpan().SequenceEqual(SHA256.HashData(file.Data));
                    }
                }else if(MeshResourceEvidence.IsVanillaEquipmentPath(resolved)){
                    var source=data.GetFile<MdlFile>(resolved);
                    if(source!=null&&source.Data.Length<=64*1024*1024)fileEqual=source.Data.AsSpan().SequenceEqual(file.Data);
                }
            }
            var live=SkeletonProbe.SampleMeshResource(a.Key.Address,meshSlot,out var probeStatus);
            if(live!=null&&live.Prefix.Length==MeshResourceEvidence.PrefixSize)
                prefixEqual=MeshResourceEvidence.MatchingBytes(MeshResourceEvidence.FilePrefix(file.Data,file.FileHeader.VertexDeclarationCount),live.Prefix);
            var again=ResolveGarmentActor();
            var dict2=tree.InvokeFunc(new[]{(ushort)a.Key.Index});
            if(again==null||!GarmentActorSelection.Matches(a.Key,again.Value.Key)||loadedPath!=path||
                !RenderSourceEvidence.SamePath(resolved,resolve.InvokeFunc(path,a.Key.Index))||
                dict2==null||dict2.Length!=1||dict2[0]==null||
                !new HashSet<string>(actual,StringComparer.OrdinalIgnoreCase).SetEquals(RenderSourceEvidence.FindActualPaths(dict2[0]!,path)))
                throw new InvalidOperationException("Actor or resource paths changed; retry");
            lines.Add($"Preview/resolved file exact equality: {(fileEqual.HasValue?fileEqual.Value.ToString():"unverified")}");
            lines.Add($"Live metadata prefix: {(prefixEqual.HasValue?prefixEqual.Value+"/256":"unavailable")}");
            lines.Add(live==null?"Render resource unavailable: "+probeStatus:$"Resource RefCount {live.RefCount} | local slot references {live.LocalSlotRefs} | load state {live.LoadState}");
            lines.Add($"Render materials reported: {live?.MaterialSamples.Length??0}");
            c2Lines=lines.ToArray();c2Status=RenderSourceEvidence.Verdict(resolved,actual,fileEqual,prefixEqual);
        }catch(Exception ex){c2Status="C2 sample unavailable: "+ex.GetType().Name;c2Lines=[];}
    }
    void DrawC2(){
        if(!ImGui.CollapsingHeader(T("C2 角色衣物資源驗證","C2 actor garment resource evidence")))return;
        if(ImGui.Button(T("比對目前生效衣物（唯讀）","Compare currently active garment (read-only)"))){c2Requested=true;c2Status="Requested";c2Lines=[];}
        ImGui.TextWrapped(c2Status);
        foreach(var line in c2Lines)ImGui.TextWrapped(line);
        ImGui.TextWrapped(T("僅手動取樣，使用選定角色及目前預覽衣物；不輸出本機路徑、角色名稱或位址。檔案相同與中繼資料吻合仍不能證明 GPU 緩衝區所有權。","Manual snapshot of selected actor and preview garment; no local paths, actor names or addresses displayed. File and metadata agreement is not GPU buffer ownership."));
    }
}
