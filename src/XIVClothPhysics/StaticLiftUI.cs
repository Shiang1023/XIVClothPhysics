using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
using System.IO.Compression;
using System.Text.Json;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    const string LiftTestPath="chara/equipment/e6119/model/c0201e6119_dwn.mdl";
    sealed class LiftLod(System.Numerics.Vector3[] points,MeshIsland[] islands){
        public System.Numerics.Vector3[] Points=points;
        public MeshIsland[] Islands=islands;
        public bool[] Selected=new bool[islands.Length];
        public float Low=points.Min(p=>p.Y),High=points.Max(p=>p.Y);
    }
    LiftLod[] liftLods=[];
    string liftFileHash="";
    string liftStatus="Not exported";
    float liftAmount=.10f,liftYaw;
    bool liftConsent,liftIsolate;
    int liftLod,liftFocus=-1;
    void ResetLiftIslands(){liftLods=[];liftFileHash="";liftLod=0;liftFocus=-1;liftConsent=false;liftStatus="Not exported";}
    void PrepareLiftIslands(MdlFile file){
        ResetLiftIslands();
        try{
            var h=file.FileHeader;
            if(h.LodCount!=3||file.Lods.Length<3||file.Meshes.Length!=6)throw new ArgumentException("Unexpected LOD layout");
            var list=new List<LiftLod>();
            for(int l=0;l<3;l++){
                int id=l*2;var m=file.Meshes[id];
                if(file.Lods[l].MeshIndex!=id||file.Lods[l].MeshCount!=2||m.MaterialIndex!=0)throw new ArgumentException("Unexpected cloth mesh");
                var e=file.VertexDeclarations[id].VertexElements.Single(x=>x.Usage==0&&x.UsageIndex==0);
                if(e.Stream!=0||e.Offset!=0||e.Type!=(l==0?2:14)||m.VertexBufferStride[0]!=(l==0?20:16))throw new ArgumentException("Unexpected position layout");
                var vb=file.Data.AsSpan(checked((int)h.VertexOffset[l]),checked((int)h.VertexBufferSize[l]));
                var ib=file.Data.AsSpan(checked((int)h.IndexOffset[l]),checked((int)h.IndexBufferSize[l]));
                var p=MeshGeometry.DecodePositions(vb,m.VertexBufferOffset[0],m.VertexBufferStride[0],0,m.VertexCount,e.Type);
                var idx=MeshGeometry.DecodeIndices(ib,2L*m.StartIndex,checked((int)m.IndexCount),p.Length);
                var islands=MeshIslands.Build(p,idx);
                if(islands.Length>128)throw new ArgumentException("Too many islands for manual review");
                list.Add(new(p,islands));
            }
            liftLods=list.ToArray();liftFileHash=DrawCorrelation.IndexFingerprint(file.Data);
        }catch(Exception ex){liftStatus="Island analysis failed: "+ex.Message;}
    }
    void DrawStaticLift(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("B7.1 裙子幾何分區與上提測試","B7.1 skirt islands and lift test"));
        if(loadedPath!=LiftTestPath){ImGui.TextUnformatted("Load c0201e6119_dwn.mdl first");return;}
        ImGui.TextWrapped(T("預設全部保護。各 LOD 分開選擇外裙分區；安全褲不勾選。相同位置的接縫頂點合併，分區不等於材質語意。","All islands protected by default. Select outer skirt islands per LOD; leave shorts unchecked. Exact coincident seams welded; islands are not semantic labels."));
        if(liftLods.Length!=3){ImGui.TextWrapped(liftStatus);return;}
        for(int l=0;l<3;l++){if(l>0)ImGui.SameLine();if(ImGui.RadioButton($"LOD{l} ({liftLods[l].Selected.Count(x=>x)}/{liftLods[l].Islands.Length})##liftLod",liftLod==l)){liftLod=l;liftFocus=-1;liftConsent=false;}}
        var current=liftLods[liftLod];
        if(ImGui.Button(T("清除所有分區選擇","Clear all island selections"))){foreach(var lod in liftLods)Array.Clear(lod.Selected);liftConsent=false;}
        if(current.Islands.Length==1)ImGui.TextWrapped(T("此 LOD 僅一個連通區，不能確認外裙與安全褲已分離；建議保持未選。","Only one connected island; outer skirt/shorts separation not verified. Leave unselected."));
        for(int i=0;i<current.Islands.Length;i++){
            var island=current.Islands[i];ImGui.PushID(i);
            if(ImGui.Checkbox($"Island {i}: {island.Vertices.Length} v / {island.Indices.Length/3} tri",ref current.Selected[i]))liftConsent=false;
            ImGui.SameLine();if(ImGui.RadioButton(T("高亮","Focus"),liftFocus==i))liftFocus=i;
            ImGui.PopID();
        }
        if(ImGui.Button(T("取消高亮","Clear focus")))liftFocus=-1;
        ImGui.Checkbox(T("只顯示高亮分區","Isolate focused island"),ref liftIsolate);
        ImGui.SliderFloat(T("分區預覽旋轉","Island view rotation"),ref liftYaw,-MathF.PI,MathF.PI);
        if(ImGui.SliderFloat(T("裙擺上提 (m)","Hem lift (m)"),ref liftAmount,.02f,.15f))liftConsent=false;
        var p=current.Points;var lo=p[0];var hi=p[0];foreach(var v in p){lo=System.Numerics.Vector3.Min(lo,v);hi=System.Numerics.Vector3.Max(hi,v);}
        var center=(lo+hi)*.5f;var radius=Math.Max(.05f,(hi-lo).Length()*.5f+liftAmount);
        var size=new System.Numerics.Vector2(Math.Max(100,ImGui.GetContentRegionAvail().X),260);
        var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();dl.AddRectFilled(top,top+size,0xFF202027);
        float scale=Math.Min(size.X,size.Y)*.46f/radius;
        var rot=System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY,liftYaw);
        System.Numerics.Vector2 Project(System.Numerics.Vector3 v){var q=System.Numerics.Vector3.Transform(v-center,rot);return top+size*.5f+new System.Numerics.Vector2(q.X,-q.Y)*scale;}
        var mask=MeshIslands.Mask(p.Length,current.Islands,Enumerable.Range(0,current.Selected.Length).Where(i=>current.Selected[i]));
        var rest=p.Select(Project).ToArray();
        var moved=p.Select((v,i)=>Project(mask[i]?v+new System.Numerics.Vector3(0,liftAmount*MeshClassification.Weight(v.Y,current.Low,current.High,.2f),0):v)).ToArray();
        void Tri(System.Numerics.Vector2[] a,int[] f,int k,uint color){var x=a[f[k]];var y=a[f[k+1]];var z=a[f[k+2]];dl.AddLine(x,y,color,1);dl.AddLine(y,z,color,1);dl.AddLine(z,x,color,1);}
        foreach(var island in current.Islands){
            if(liftIsolate&&liftFocus>=0&&island.Id!=liftFocus)continue;
            uint color=island.Id==liftFocus?0xFF50D5FF:current.Selected[island.Id]?0xFF69D5A4:0xFF999999;
            for(int k=0;k<island.Indices.Length;k+=3){if(current.Selected[island.Id])Tri(rest,island.Indices,k,0x665F6069);Tri(moved,island.Indices,k,color);}
        }
        ImGui.Dummy(size);
        ImGui.TextWrapped(T("綠色=選取變形，黃色=高亮，灰色=保護；淡灰=原始線框。","Green=selected lift, yellow=focus, gray=protected; faint gray=rest."));
        int total=liftLods.Sum(l=>l.Selected.Count(x=>x));
        ImGui.TextWrapped($"Selected islands: {total} | LODs selected: {liftLods.Count(l=>l.Selected.Any(x=>x))}/3. Unselected LODs unchanged.");
        ImGui.Checkbox(T("確認只選外裙分區，僅本機測試","Confirm only outer skirt islands; local test"),ref liftConsent);
        bool ready=total>0&&liftConsent;
        if(ImGui.Button(T("產生 B7.1 分區上提測試 MOD","Export B7.1 masked lift test mod"))){
            if(ready){liftConsent=false;ExportStaticLift();}else liftStatus="Select and confirm outer skirt islands first";
        }
        ImGui.TextWrapped(liftStatus);
    }
    void ExportStaticLift(){
        liftStatus="Export failed";
        try{
            if(loadedPath!=LiftTestPath||!client.IsLoggedIn||objects.LocalPlayer is not {} player)throw new InvalidOperationException("Load and equip the original e6119 skirt");
            var live=SkeletonProbe.SampleMeshResource(player.Address,3,out var sampleStatus);
            if(live==null||live.Name!=LiftTestPath||live.ShapeMask!=0)throw new InvalidOperationException("Original live model unavailable or active shape keys: "+sampleStatus);
            var file=data.GetFile<MdlFile>(LiftTestPath)??throw new InvalidOperationException("Vanilla MDL unavailable");
            if(liftLods.Length!=3||DrawCorrelation.IndexFingerprint(file.Data)!=liftFileHash)throw new InvalidOperationException("File changed; reload and review islands");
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
                    if(j==0&&liftLods[l].Selected.Any(x=>x)){
                        var selected=liftLods[l];var mask=MeshIslands.Mask(m.VertexCount,selected.Islands,Enumerable.Range(0,selected.Selected.Length).Where(i=>selected.Selected[i]));
                        targets.Add(new((long)h.VertexOffset[l]+m.VertexBufferOffset[0],m.VertexBufferStride[0],0,m.VertexCount,decl[0].Type,mask));
                    }
                }
                if(h.VertexBufferSize[l]>int.MaxValue||!StaticMeshLift.ValidDisjoint(streams,(int)h.VertexBufferSize[l]))
                    throw new InvalidOperationException("Overlapping vertex streams");
            }
            if(!StaticMeshLift.ValidDisjoint(allRegions,file.Data.Length))throw new InvalidOperationException("Overlapping MDL buffer regions");
            var result=StaticMeshLift.Apply(file.Data,targets,liftAmount,.2f);
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"XIVClothPhysics","Research");
            Directory.CreateDirectory(folder);
            string tag=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6];
            string output=Path.Combine(folder,"B71-e6119-MaskedLift-"+tag+".pmp");
            string temp=output+".tmp";
            try{
                // Legacy Penumbra mod layout (meta + default option); current client import remains to be tested.
                using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create)){
                    void Write(string name,byte[] bytes){using var stream=zip.CreateEntry(name).Open();stream.Write(bytes);}
                    void Json(string name,object obj)=>Write(name,JsonSerializer.SerializeToUtf8Bytes(obj,new JsonSerializerOptions{WriteIndented=true}));
                    Json("meta.json",new {FileVersion=3,Name="XIVCloth B7.1 Masked Lift "+tag,Author="Local test",Description="Local e6119 masked static lift; disable to restore. No live physics.",Version="0.5.7.1",Website="",ModTags=Array.Empty<string>()});
                    const string relative="files/c0201e6119_dwn.mdl";
                    Json("default_mod.json",new {Name="Default",Description="",Files=new Dictionary<string,string>{{LiftTestPath,relative}},FileSwaps=new Dictionary<string,string>(),Manipulations=Array.Empty<object>()});
                    Write(relative,result.Data);
                }
                File.Move(temp,output);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            liftStatus=$"Exported {result.Changed} vertices / {result.ChangedBytes} bytes across {targets.Count}/3 LODs; all unselected/fixed and non-Y bytes identical. "+output;
        }catch(Exception ex){liftStatus="Export failed: "+ex.Message;}
    }
}
