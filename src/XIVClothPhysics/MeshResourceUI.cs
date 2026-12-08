using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    SkeletonProbe.MeshResourceSample? resourceSample;
    string resourceStatus="Not sampled",prefixStatus="Not compared";
    void CaptureMeshResource(){
        resourceSample=null;prefixStatus="Not compared";
        if(!client.IsLoggedIn||GarmentSourceAddress() is not {} address){resourceStatus="No actor";return;}
        resourceSample=SkeletonProbe.SampleMeshResource(address,meshSlot,out resourceStatus);
        if(resourceSample is not {} sample)return;
        if(!MeshResourceEvidence.IsVanillaEquipmentPath(sample.Name)){
            prefixStatus="Non-vanilla or opaque resource name; no automatic file access";return;
        }
        if(sample.Prefix.Length==0){prefixStatus="ModelData prefix unavailable";return;}
        try{
            var file=(MdlFile?)data.GetFile<LocalPreviewMdlFile>(sample.Name);
            if(file==null){prefixStatus="Named vanilla file not found";return;}
            var bytes=MeshResourceEvidence.FilePrefix(file.Data,file.FileHeader.VertexDeclarationCount);
            int equal=MeshResourceEvidence.MatchingBytes(bytes,sample.Prefix);
            prefixStatus=$"Metadata prefix: {equal}/{bytes.Length} bytes equal (not vertex/index data)";
        }catch(Exception ex){prefixStatus="File comparison skipped: "+ex.GetType().Name+": "+ex.Message;}
    }
    void DrawMeshResource(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("V0.5M-B 實際渲染模型資源（唯讀）","V0.5M-B render resource snapshot (read-only)"));
        ImGui.TextWrapped(T("選上方裝備部位後手動取樣；不呼叫原生函式、不修改資源。","Select equipment above, then sample manually; no native calls or resource writes."));
        if(ImGui.Button(T("讀取實際渲染資源","Inspect actual render resource")))CaptureMeshResource();
        ImGui.TextWrapped(resourceStatus);
        if(resourceSample is not {} s)return;
        ImGui.TextWrapped($"Snapshot slot: {s.Slot} | resource name: {s.Name}");
        ImGui.TextWrapped($"RefCount: {s.RefCount} | LoadState: {s.LoadState} | Local slots: {(s.LocalSlotRefs<0?"unknown":s.LocalSlotRefs.ToString())}");
        ImGui.TextWrapped($"FileSize fields: {s.FileSize} / {s.FileSize2} / {s.FileSize3} | Bones: {s.Bones} | Materials: {s.Materials}");
        ImGui.TextUnformatted($"Attribute mask: 0x{s.AttributeMask:X8} | Shape mask: 0x{s.ShapeMask:X8}");
        ImGui.TextWrapped(prefixStatus);
        foreach(var mat in s.MaterialSamples)ImGui.TextWrapped($"Render material slot {mat.Index}: {mat.Name} | Shader: {mat.Shader}");
        if(s.MaterialSamples.Length==0)ImGui.TextUnformatted("Render material snapshot unavailable");
        if(loadedPath.Length>0)ImGui.TextWrapped($"Preview path comparison: {(loadedPath==s.Name?"same name":"different name")}");
        if(MeshResourceEvidence.IsVanillaEquipmentPath(s.Name)&&ImGui.Button(T("預覽此資源的原版檔案","Preview named vanilla file"))){
            mdlPath=s.Name;LoadMesh();
        }
        ImGui.TextWrapped(T("僅資源名稱及中繼資料比對。RefCount 不代表角色數；同名不證明頂點相同。尚未定位 GPU 頂點／索引緩衝區。","Name and metadata only. RefCount is not character count; same name is not vertex equality. GPU vertex/index buffers are not located."));
    }
}
