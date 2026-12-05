using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    sealed record CaptureCandidate(int lod,int mesh,int submesh,int material,uint start,uint count,string index_sha256,int stream,int stride,int position_offset,int position_type,string material_name,int vertex_count,int position_bytes,string position_sha256);
    CaptureCandidate[] captureCandidates=[];
    string captureExportStatus="";
    void ExportCaptureManifest(){
        captureExportStatus="";
        try{
            if(loadedPath.Length==0||captureCandidates.Length==0)throw new InvalidOperationException("Load an MDL first");
            var folder=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"XIVClothPhysics","Research");
            System.IO.Directory.CreateDirectory(folder);
            // No raw model data, native addresses or full local mod file paths.
            var snapshot=resourceSample;
            var materials=loadedLocalModel==null&&snapshot!=null&&snapshot.Name==loadedPath?snapshot.MaterialSamples.Select(m=>new {index=m.Index,shader=m.Shader.Split('/','\\').Last()}).ToArray():null;
            var output=new {schema=1,source=loadedLocalModel!=null?"local_mdl":"vanilla_mdl",model=loadedPath,candidates=captureCandidates,render_shaders=materials};
            string path=System.IO.Path.Combine(folder,(loadedLocalModel!=null?"b73-local-":"b6-")+loadedPath.Split('/').Last().Replace(".mdl",".json"));
            System.IO.File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(output,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            captureExportStatus="Exported: "+path;
        }catch(Exception e){captureExportStatus="Export failed: "+e.Message;}
    }
    DrawCandidate[] drawCandidates=[];
    string[] drawLayouts=[];
    string drawStatus="No file-side draw candidates",drawCount="",drawStart="";
    bool showDrawResearch=true;
    void BuildDrawResearch(MdlFile file){
        drawCandidates=[];captureCandidates=[];drawLayouts=[];captureExportStatus="";drawStatus="Not available";
        try{
            var c=new List<DrawCandidate>();var lines=new List<string>();var export=new List<CaptureCandidate>();
            for(int l=0;l<Math.Min(3,Math.Min((int)file.FileHeader.LodCount,file.Lods.Length));l++){
                var lod=file.Lods[l];int first=lod.MeshIndex,count=lod.MeshCount;
                if(count==0)continue;
                if(count>128||first+count>file.Meshes.Length||first+count>file.VertexDeclarations.Length)throw new ArgumentException("Invalid LOD range");
                var h=file.FileHeader;
                var ib=file.Data.AsSpan(checked((int)h.IndexOffset[l]),checked((int)h.IndexBufferSize[l]));
                var vb=file.Data.AsSpan(checked((int)h.VertexOffset[l]),checked((int)h.VertexBufferSize[l]));
                for(int i=first;i<first+count;i++){
                    var m=file.Meshes[i];
                    if(m.IndexCount>MeshGeometry.MaxIndices||!DrawCorrelation.ValidRange(m.StartIndex,m.IndexCount,m.StartIndex,m.IndexCount))throw new ArgumentException("Invalid mesh index count");
                    var indexBytes=ib.Slice(checked((int)(2L*m.StartIndex)),checked((int)(2L*m.IndexCount)));
                    var decl=file.VertexDeclarations[i].VertexElements.Where(e=>e.Usage==0&&e.UsageIndex==0).ToArray();
                    string pos="unknown";
                    int stream=-1,stride=-1,offset=-1,type=-1;
                    long streamOffset=-1;
                    string material=m.MaterialIndex<file.MaterialNameOffsets.Length?MeshClassification.ReadString(file.Strings,file.MaterialNameOffsets[m.MaterialIndex]):"";
                    void AddExport(ReadOnlySpan<byte> buffer,ReadOnlySpan<byte> vertices,int sub,uint start,uint n){
                        var raw=buffer.Slice(checked((int)(2L*start)),checked((int)(2L*n)));
                        string fingerprint="";
                        try{fingerprint=IndexedPositionEvidence.Fingerprint(vertices,raw,streamOffset,stride,offset,type,m.VertexCount);}
                        catch(ArgumentException){/* unsupported data stays explicitly unavailable */}
                        export.Add(new(l,i,sub,m.MaterialIndex,start,n,DrawCorrelation.IndexFingerprint(raw),stream,stride,offset,type,material,m.VertexCount,IndexedPositionEvidence.Width(type),fingerprint));
                    }
                    if(decl.Length==1){var e=decl[0];if(e.Stream<m.VertexStreamCount&&e.Stream<m.VertexBufferStride.Length&&e.Stream<m.VertexBufferOffset.Length)
                        {stream=e.Stream;stride=m.VertexBufferStride[e.Stream];offset=e.Offset;type=e.Type;streamOffset=m.VertexBufferOffset[e.Stream];pos=$"stream {e.Stream}, stride {stride}, offset {offset}, type {type}, stream file offset {m.VertexBufferOffset[e.Stream]}";}}
                    c.Add(new(l,i,-1,m.MaterialIndex,m.StartIndex,m.IndexCount,m.StartIndex));
                    AddExport(ib,vb,-1,m.StartIndex,m.IndexCount);
                    lines.Add($"LOD{l} Mesh {i} mat {m.MaterialIndex}: {m.VertexCount} v, {m.IndexCount} indices, start {m.StartIndex}; position {pos}; index SHA256 {DrawCorrelation.IndexFingerprint(indexBytes)}");
                    if(m.SubMeshCount>128||m.SubMeshIndex+m.SubMeshCount>file.Submeshes.Length)throw new ArgumentException("Invalid submesh range");
                    for(int s=0;s<m.SubMeshCount;s++){
                        int idx=m.SubMeshIndex+s;var sub=file.Submeshes[idx];
                        if(!DrawCorrelation.ValidRange(m.StartIndex,m.IndexCount,sub.IndexOffset,sub.IndexCount)){lines.Add($"LOD{l} Mesh {i} Sub {idx}: range not comparable");continue;}
                        c.Add(new(l,i,idx,m.MaterialIndex,sub.IndexOffset,sub.IndexCount,m.StartIndex));
                        AddExport(ib,vb,idx,sub.IndexOffset,sub.IndexCount);
                    }
                }
            }
            captureCandidates=export.ToArray();drawCandidates=c.ToArray();drawLayouts=lines.ToArray();drawStatus=$"{c.Count} file-side candidates; {export.Count(x=>x.position_sha256.Length>0)} indexed position fingerprints; no GPU binding captured";
        }catch(Exception e){drawStatus="Draw metadata unavailable: "+e.GetType().Name+": "+e.Message;}
    }
    void DrawBufferResearch(){
        ImGui.Separator();
        if(ImGui.Button(T("匯出 B6 頂點及索引比對清單","Export B6 position/index manifest")))ExportCaptureManifest();
        ImGui.TextWrapped(captureExportStatus);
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
