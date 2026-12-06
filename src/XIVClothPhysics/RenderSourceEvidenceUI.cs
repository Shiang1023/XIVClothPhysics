using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
using System.Security.Cryptography;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    bool c2Requested,c3ExportRequested;
    LiftMesh? c3RequestedMesh;
    string c3Status="Not exported";
    string c2Status="Not sampled";
    string[] c2Lines=[];
    // Run on framework update, not on the render UI callback. No IPC subscriptions,
    // no writes to Penumbra, no redraw or native calls.
    void SampleC2(){
        c2Requested=false;c2Lines=[];c2Status="Sampling";
        var snapshot=pendingSnapshot;pendingSnapshot=null;
        bool export=c3ExportRequested;var selected=c3RequestedMesh;
        c3ExportRequested=false;c3RequestedMesh=null;
        if(export)c3Status="Checking current source";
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
            var live=SkeletonProbe.SampleMeshResource(a.Key.Address,meshSlot,out var probeStatus,includeCallbacks:true);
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
            if(live?.Callbacks is {} callbacks){
                lines.Add($"C4 model callback: {callbacks.Model}");
                lines.Add($"C4 material callback: {callbacks.Material}");
            }
            lines.Add(live==null?"Render resource unavailable: "+probeStatus:$"Resource RefCount {live.RefCount} | local slot references {live.LocalSlotRefs} | load state {live.LoadState}");
            lines.Add($"Render materials reported: {live?.MaterialSamples.Length??0}");
            c2Lines=lines.ToArray();c2Status=RenderSourceEvidence.Verdict(resolved,actual,fileEqual,prefixEqual);
            if(snapshot!=null){
                if(fileEqual!=true||prefixEqual!=MeshResourceEvidence.PrefixSize||live==null||
                   !GarmentActorSelection.Matches(snapshot.Actor,a.Key)||!ReferenceEquals(garmentSource,snapshot.Mesh))
                    throw new InvalidOperationException("Actor, equipment or source changed; take a new frame");
                SaveSolverSnapshot(snapshot,file,live);
            }
            if(export){
                if(actual.Length!=1||!RenderSourceEvidence.SamePath(resolved,actual[0])||fileEqual!=true||
                   prefixEqual!=MeshResourceEvidence.PrefixSize||live==null)
                    throw new InvalidOperationException("C3 requires agreeing source evidence");
                if(selected==null||!ReferenceEquals(selected,garmentSource)||!selected.CanSelect||
                   selected.SelectedFaceCount!=selected.Indices.Length/3)
                    throw new InvalidOperationException("C3 requires the same whole cloth mesh");
                BuildDrawResearch(file);
                var targets=captureCandidates.Where(c=>c.lod==selected.Lod&&c.mesh==selected.MeshId&&c.submesh==-1).ToArray();
                if(targets.Length!=1||targets[0].position_sha256.Length!=64||targets[0].vertex_count!=selected.Points.Length||
                   targets[0].count!=selected.Indices.Length)
                    throw new InvalidOperationException("Target fingerprint unavailable");
                var output=new {schema=1,source=loadedLocalModel!=null?"local_mdl":"vanilla_mdl",model=path,
                    candidates=captureCandidates,render_shaders=live.MaterialSamples.Select(m=>new {index=m.Index,shader=m.Shader.Split('/','\\').Last()}).ToArray(),
                    c3=new {version=1,source_snapshot_verified=true,mdl_sha256=Convert.ToHexString(SHA256.HashData(file.Data)),
                        render_callbacks=live.Callbacks,target_lod=selected.Lod,target_mesh=selected.MeshId,target_indices=selected.Indices.Length,
                        target_vertices=selected.Points.Length,source_prefix_matches=prefixEqual.Value}};
                var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"XIVClothPhysics","Research");
                Directory.CreateDirectory(folder);
                string dest=Path.Combine(folder,"C3-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]+".json");
                using(var fs=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    System.Text.Json.JsonSerializer.Serialize(fs,output,new System.Text.Json.JsonSerializerOptions{WriteIndented=true});
                c3Status=$"Exported C3 | LOD {selected.Lod} Mesh {selected.MeshId} | {selected.Points.Length} vertices | {selected.Indices.Length} indices | "+dest;
            }
        }catch(Exception ex){if(snapshot!=null)snapshotStatus="Snapshot: "+ex.Message;if(export)c3Status="C3 export unavailable: "+ex.GetType().Name+" / check source and whole cloth selection";else{c2Status="C2 sample unavailable: "+ex.GetType().Name;c2Lines=[];}}
    }
    void DrawC2(){
        if(!ImGui.CollapsingHeader(T("C2 角色衣物資源驗證","C2 actor garment resource evidence")))return;
        if(ImGui.Button(T("比對目前生效衣物（唯讀）","Compare currently active garment (read-only)"))){c2Requested=true;c2Status="Requested";c2Lines=[];}
        ImGui.TextWrapped(c2Status);
        foreach(var line in c2Lines)ImGui.TextWrapped(line);
        if(ImGui.Button(T("C3 驗證並匯出渲染指紋","C3 verify and export render fingerprints"))){c3RequestedMesh=garmentSource;c3ExportRequested=true;c2Requested=true;c3Status="Requested";}
        ImGui.TextWrapped(c3Status);
        ImGui.TextWrapped(T("匯出目前完整布料 Mesh 的指紋及其他網格候選；不包含原始頂點、角色位址或本機 MOD 路徑。","Exports whole cloth fingerprints and other mesh candidates, no raw vertices, actor addresses or local mod paths."));
        ImGui.TextWrapped(T("僅手動取樣，使用選定角色及目前預覽衣物；不輸出本機路徑、角色名稱或位址。檔案相同與中繼資料吻合仍不能證明 GPU 緩衝區所有權。","Manual snapshot of selected actor and preview garment; no local paths, actor names or addresses displayed. File and metadata agreement is not GPU buffer ownership."));
    }
}
