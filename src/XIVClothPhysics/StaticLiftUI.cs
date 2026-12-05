using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
using System.IO.Compression;
using System.Text.Json;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    const string LiftTestPath="chara/equipment/e6119/model/c0201e6119_dwn.mdl";
    string liftStatus="Not exported";
    float liftAmount=.10f;
    bool liftConsent;
    void DrawStaticLift(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("B7 靜態裙擺上提測試（本機匯出）","B7 static skirt lift (local export)"));
        ImGui.TextWrapped(T("只支援已驗證 e6119 原版裙子。產生獨立測試 MOD，需手動匯入 Penumbra；不是即時物理或 GPU 寫回。","Only verified vanilla e6119 skirt. Exports separate test mod for manual Penumbra import; not live physics or GPU writeback."));
        if(loadedPath!=LiftTestPath){ImGui.TextUnformatted("Load c0201e6119_dwn.mdl first");return;}
        ImGui.SliderFloat(T("裙擺上提 (m)","Hem lift (m)"),ref liftAmount,.02f,.15f);
        ImGui.Checkbox(T("確認原版裙子，僅本機測試","Confirm vanilla skirt, local test only"),ref liftConsent);
        if(liftConsent&&ImGui.Button(T("產生裙擺上提測試 MOD","Export static lift test mod"))){liftConsent=false;ExportStaticLift();}
        ImGui.TextWrapped(liftStatus);
    }
    void ExportStaticLift(){
        liftStatus="Export failed";
        try{
            if(loadedPath!=LiftTestPath||!client.IsLoggedIn||objects.LocalPlayer is not {} player)throw new InvalidOperationException("Load and equip the original e6119 skirt");
            var live=SkeletonProbe.SampleMeshResource(player.Address,3,out var sampleStatus);
            if(live==null||live.Name!=LiftTestPath||live.ShapeMask!=0)throw new InvalidOperationException("Original live model unavailable or active shape keys: "+sampleStatus);
            var file=data.GetFile<MdlFile>(LiftTestPath)??throw new InvalidOperationException("Vanilla MDL unavailable");
            var h=file.FileHeader;
            if(file.Data.Length>64*1024*1024||h.LodCount!=3||file.Lods.Length<3||file.Meshes.Length!=6||
               file.MaterialNameOffsets.Length!=2||file.TerrainShadowMeshes.Length!=0)
                throw new InvalidOperationException("Unexpected e6119 layout; no export");
            if(live.Prefix.Length!=256||!MeshResourceEvidence.FilePrefix(file.Data,h.VertexDeclarationCount).SequenceEqual(live.Prefix))
                throw new InvalidOperationException("Vanilla metadata mismatch");
            var material0=MeshClassification.ReadString(file.Strings,file.MaterialNameOffsets[0]);
            var material1=MeshClassification.ReadString(file.Strings,file.MaterialNameOffsets[1]);
            if(material0!="/mt_c0101e6119_dwn_a.mtrl"||material1!="/mt_c0201b0001_a.mtrl"||
               !live.MaterialSamples.Any(m=>m.Index==1&&m.Shader.EndsWith("/skin.shpk",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Unexpected material or skin shader; no export");
            int[] expectedCloth=[442,314,154],expectedSkin=[260,182,96];
            uint[] expectedClothIndices=[1842,1131,453],expectedSkinIndices=[1080,660,264];
            var targets=new List<LiftStream>();var allRegions=new List<FileStreamRange>();
            for(int l=0;l<3;l++){
                var lod=file.Lods[l];
                if(lod.MeshIndex!=l*2||lod.MeshCount!=2)throw new InvalidOperationException("Unexpected LOD mesh range");
                allRegions.Add(new(h.VertexOffset[l],h.VertexBufferSize[l]));
                allRegions.Add(new(h.IndexOffset[l],h.IndexBufferSize[l]));
                var streams=new List<FileStreamRange>();
                for(int j=0;j<2;j++){
                    int id=l*2+j;var m=file.Meshes[id];
                    int expected=j==0?expectedCloth[l]:expectedSkin[l];
                    if(m.MaterialIndex!=j||m.VertexCount!=expected||m.IndexCount!=(j==0?expectedClothIndices[l]:expectedSkinIndices[l])||
                       m.VertexStreamCount<1||m.VertexStreamCount>m.VertexBufferOffset.Length||m.VertexStreamCount>m.VertexBufferStride.Length)
                        throw new InvalidOperationException("Unexpected mesh identity");
                    // Verify every declared vertex stream for both meshes is disjoint within this LOD.
                    for(int k=0;k<m.VertexStreamCount;k++){
                        long start=m.VertexBufferOffset[k],length=(long)m.VertexBufferStride[k]*m.VertexCount;
                        streams.Add(new(start,length));
                    }
                    var decl=file.VertexDeclarations[id].VertexElements.Where(e=>e.Usage==0&&e.UsageIndex==0).ToArray();
                    if(decl.Length!=1||decl[0].Stream!=0||decl[0].Offset!=0||decl[0].Type!=(l==0?2:14)||m.VertexBufferStride[0]!=(l==0?20:16))
                        throw new InvalidOperationException("Unexpected position declaration");
                    if(j==0)targets.Add(new((long)h.VertexOffset[l]+m.VertexBufferOffset[0],m.VertexBufferStride[0],0,m.VertexCount,decl[0].Type));
                }
                if(h.VertexBufferSize[l]>int.MaxValue||!StaticMeshLift.ValidDisjoint(streams,(int)h.VertexBufferSize[l]))
                    throw new InvalidOperationException("Overlapping vertex streams");
            }
            if(!StaticMeshLift.ValidDisjoint(allRegions,file.Data.Length))throw new InvalidOperationException("Overlapping MDL buffer regions");
            var result=StaticMeshLift.Apply(file.Data,targets,liftAmount,.2f);
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"XIVClothPhysics","Research");
            Directory.CreateDirectory(folder);
            string tag=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6];
            string output=Path.Combine(folder,"B7-e6119-Lift-"+tag+".pmp");
            string temp=output+".tmp";
            try{
                // Legacy Penumbra mod layout (meta + default option); current client import remains to be tested.
                using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create)){
                    void Write(string name,byte[] bytes){using var stream=zip.CreateEntry(name).Open();stream.Write(bytes);}
                    void Json(string name,object obj)=>Write(name,JsonSerializer.SerializeToUtf8Bytes(obj,new JsonSerializerOptions{WriteIndented=true}));
                    Json("meta.json",new {FileVersion=3,Name="XIVCloth B7 Static Lift "+tag,Author="Local test",Description="Local e6119 static lift; disable to restore. No live physics.",Version="0.5.7",Website="",ModTags=Array.Empty<string>()});
                    const string relative="files/c0201e6119_dwn.mdl";
                    Json("default_mod.json",new {Name="Default",Description="",Files=new Dictionary<string,string>{{LiftTestPath,relative}},FileSwaps=new Dictionary<string,string>(),Manipulations=Array.Empty<object>()});
                    Write(relative,result.Data);
                }
                File.Move(temp,output);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            liftStatus=$"Exported {result.Changed} vertices / {result.ChangedBytes} bytes across 3 LODs; all non-target bytes identical. "+output;
        }catch(Exception ex){liftStatus="Export failed: "+ex.Message;}
    }
}
