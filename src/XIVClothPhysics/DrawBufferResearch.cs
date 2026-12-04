using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    DrawCandidate[] drawCandidates=[];
    string[] drawLayouts=[];
    string drawStatus="No file-side draw candidates",drawCount="",drawStart="";
    bool showDrawResearch=true;
    void BuildDrawResearch(MdlFile file){
        drawCandidates=[];drawLayouts=[];drawStatus="Not available";
        try{
            var c=new List<DrawCandidate>();var lines=new List<string>();
            for(int l=0;l<Math.Min(3,Math.Min((int)file.FileHeader.LodCount,file.Lods.Length));l++){
                var lod=file.Lods[l];int first=lod.MeshIndex,count=lod.MeshCount;
                if(count==0)continue;
                if(count>128||first+count>file.Meshes.Length||first+count>file.VertexDeclarations.Length)throw new ArgumentException("Invalid LOD range");
                var h=file.FileHeader;
                var ib=file.Data.AsSpan(checked((int)h.IndexOffset[l]),checked((int)h.IndexBufferSize[l]));
                for(int i=first;i<first+count;i++){
                    var m=file.Meshes[i];
                    if(m.IndexCount>MeshGeometry.MaxIndices||!DrawCorrelation.ValidRange(m.StartIndex,m.IndexCount,m.StartIndex,m.IndexCount))throw new ArgumentException("Invalid mesh index count");
                    var indexBytes=ib.Slice(checked((int)(2L*m.StartIndex)),checked((int)(2L*m.IndexCount)));
                    var decl=file.VertexDeclarations[i].VertexElements.Where(e=>e.Usage==0&&e.UsageIndex==0).ToArray();
                    string pos="unknown";
                    if(decl.Length==1){var e=decl[0];if(e.Stream<m.VertexStreamCount&&e.Stream<m.VertexBufferStride.Length&&e.Stream<m.VertexBufferOffset.Length)
                        pos=$"stream {e.Stream}, stride {m.VertexBufferStride[e.Stream]}, offset {e.Offset}, type {e.Type}, stream file offset {m.VertexBufferOffset[e.Stream]}";}
                    c.Add(new(l,i,-1,m.MaterialIndex,m.StartIndex,m.IndexCount,m.StartIndex));
                    lines.Add($"LOD{l} Mesh {i} mat {m.MaterialIndex}: {m.VertexCount} v, {m.IndexCount} indices, start {m.StartIndex}; position {pos}; index SHA256 {DrawCorrelation.IndexFingerprint(indexBytes)}");
                    if(m.SubMeshCount>128||m.SubMeshIndex+m.SubMeshCount>file.Submeshes.Length)throw new ArgumentException("Invalid submesh range");
                    for(int s=0;s<m.SubMeshCount;s++){
                        int idx=m.SubMeshIndex+s;var sub=file.Submeshes[idx];
                        if(!DrawCorrelation.ValidRange(m.StartIndex,m.IndexCount,sub.IndexOffset,sub.IndexCount)){lines.Add($"LOD{l} Mesh {i} Sub {idx}: range not comparable");continue;}
                        c.Add(new(l,i,idx,m.MaterialIndex,sub.IndexOffset,sub.IndexCount,m.StartIndex));
                    }
                }
            }
            drawCandidates=c.ToArray();drawLayouts=lines.ToArray();drawStatus=$"{c.Count} file-side candidates (whole mesh + submesh); no GPU binding captured";
        }catch(Exception e){drawStatus="Draw metadata unavailable: "+e.GetType().Name+": "+e.Message;}
    }
    void DrawBufferResearch(){
        ImGui.Separator();
        ImGui.Checkbox(T("B3 繪製特徵研究","B3 draw correlation"),ref showDrawResearch);
        if(!showDrawResearch)return;
        ImGui.TextWrapped(drawStatus);
        ImGui.TextWrapped(T("下列是 MDL 檔案端資料，不是 GPU 位址。可比對獨立圖形擷取的 DrawIndexed 參數；即使吻合也只是候選。","File-side data, not GPU addresses. Compare to independently captured DrawIndexed parameters; even matches are candidates only."));
        foreach(var line in drawLayouts)ImGui.TextWrapped(line);
        foreach(var c in drawCandidates.Where(c=>c.Submesh>=0))
            ImGui.TextUnformatted($"LOD{c.Lod} Mesh {c.Mesh} Sub {c.Submesh}: count {c.Count}, start {c.Start}, relative {c.RelativeStart}");
        ImGui.InputText("Captured IndexCount",ref drawCount,20);
        ImGui.InputText("Captured StartIndex (optional)",ref drawStart,20);
        if(uint.TryParse(drawCount,out uint n)&&n>0&&(drawStart.Length==0||uint.TryParse(drawStart,out _))){
            uint? start=uint.TryParse(drawStart,out uint value)?value:null;
            var matches=DrawCorrelation.Match(drawCandidates,n,start);
            ImGui.TextUnformatted($"Candidates: {matches.Length} (not proof of GPU identity)");
            foreach(var c in matches)ImGui.TextUnformatted($"LOD{c.Lod} Mesh {c.Mesh} Sub {c.Submesh} mat {c.Material}");
        }
        ImGui.TextWrapped(T("不同 LOD、可見性、渲染批次、IB 綁定偏移均可能改變參數；需要實際 Mesh Viewer、資源 ID 與 index bytes 比對。","LOD, visibility, batching and IB binding offsets can change parameters; verify with actual Mesh Viewer, resource IDs and index bytes."));
    }
}
