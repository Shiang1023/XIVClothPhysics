using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    sealed class PreviewMesh(int id,Vector3[] points,int[] indices,string material,string[] details) {
        public int Id=id;
        public Vector3[] Points=points;
        public int[] Indices=indices;
        public string Material=material;
        public string[] Details=details;
        public MeshRole Suggested=MeshClassification.Suggest(material);
        public MeshRole Role=MeshClassification.Suggest(material);
        public bool Enabled=false;
        public float FixedFraction=.2f;
        public float Low=points.Min(p=>p.Y), High=points.Max(p=>p.Y);
        public int Movable=>Role==MeshRole.Cloth&&Enabled?Points.Count(p=>MeshClassification.Weight(p.Y,Low,High,FixedFraction)>0):0;
    }
    bool meshMask=true,meshDetails;
    static string DescribeRole(MeshRole role)=>role switch{
        MeshRole.Body=>"Body / 皮膚",MeshRole.EquipmentCandidate=>"Equipment / 裝備候選",
        MeshRole.Cloth=>"Cloth / 布料",MeshRole.Rigid=>"Rigid / 硬質",_=>"Unknown / 未知"};
    static string[] MeshDetails(MdlFile file,int meshId){
        var m=file.Meshes[meshId];var details=new List<string>();
        if(m.BoneTableIndex<file.BoneTables.Length){
            var b=file.BoneTables[m.BoneTableIndex];
            var names=b.BoneIndex.Take(Math.Min((int)b.BoneCount,b.BoneIndex.Length))
                .Select(i=>i<file.BoneNameOffsets.Length?MeshClassification.ReadString(file.Strings,file.BoneNameOffsets[i]):"?");
            details.Add("Bone palette (not per-vertex weights): "+string.Join(", ",names));
        }else details.Add("Bone palette: unavailable");
        details.Add(WeightDetails(file,0,meshId));
        details.Add($"Submeshes: {m.SubMeshCount}");
        for(int i=0;i<m.SubMeshCount&&i<128;i++){
            int idx=m.SubMeshIndex+i;if(idx>=file.Submeshes.Length){details.Add("Invalid submesh range");break;}
            var sub=file.Submeshes[idx];var names=new List<string>();
            for(int bit=0;bit<Math.Min(32,file.AttributeNameOffsets.Length);bit++)
                if((sub.AttributeIndexMask&(1u<<bit))!=0)names.Add(MeshClassification.ReadString(file.Strings,file.AttributeNameOffsets[bit]));
            details.Add($"Sub {idx}: index offset {sub.IndexOffset}, count {sub.IndexCount}, mask 0x{sub.AttributeIndexMask:X8} {string.Join(", ",names)}");
        }
        return details.ToArray();
    }
    PreviewMesh[] meshParts=[];
    string mdlPath="",meshStatus="尚未載入 / Not loaded";
    string[] meshCandidates=[];
    string searchedPath="",loadedPath="";
    bool loadedAlternative;
    int meshSlot=1,meshSelection=-1,meshMode=0;
    float meshAmplitude=.12f,meshYaw;
    bool meshAnimate=true,meshGhost=true;
    static readonly uint[] meshColors=[0xFF69D5A4,0xFFDAAA75,0xFFBFA2F5,0xFF79A8F0,0xFFB7DBE4];
    void LoadMesh(string? selectedPath=null){
        bool explicitChoice=selectedPath!=null;
        ResetLiftRegions();ResetLocalModel();loadedPath="";loadedAlternative=false;
        if(!explicitChoice){meshCandidates=[];searchedPath=mdlPath.Trim().ToLowerInvariant();}
        meshParts=[];meshSelection=-1;
        try{
            string path=selectedPath??searchedPath;
            if(!Regex.IsMatch(path,@"^chara/equipment/e[0-9]{4}/model/c[0-9]{4}e[0-9]{4}_(met|top|glv|dwn|sho)\.mdl$"))throw new ArgumentException("Enter a vanilla equipment MDL path");
            var candidates=EquipmentMeshCandidates.Enumerate(path);
            if(!data.FileExists(path)){
                if(explicitChoice)throw new ArgumentException("Selected candidate no longer exists");
                meshCandidates=candidates.Skip(1).Where(candidate=>data.FileExists(candidate)).ToArray();
                meshStatus=meshCandidates.Length==0?"No playable race candidate found; verify exact path in TexTools.":$"Exact MDL absent. Found {meshCandidates.Length} alternate vanilla model(s); select one below.";
                return;
            }
            var file=(MdlFile?)data.GetFile<LocalPreviewMdlFile>(path);
            if(file==null)throw new ArgumentException("Existing MDL could not be loaded");
            PopulateMeshPreview(file,path,explicitChoice);
        }catch(Exception ex){meshStatus=ex.GetType().Name+": "+ex.Message;}
    }
    void PopulateMeshPreview(MdlFile file,string path,bool explicitChoice){
            if(file.Data.Length>64*1024*1024||file.FileHeader.LodCount<1||file.Lods.Length<1)throw new ArgumentException("Unsupported MDL size or LOD");
            var lod=file.Lods[0];var h=file.FileHeader;
            var vb=file.Data.AsSpan(checked((int)h.VertexOffset[0]),checked((int)h.VertexBufferSize[0]));
            var ib=file.Data.AsSpan(checked((int)h.IndexOffset[0]),checked((int)h.IndexBufferSize[0]));
            int first=lod.MeshIndex,count=lod.MeshCount;
            if(count<1||count>128||first+count>file.Meshes.Length||first+count>file.VertexDeclarations.Length)throw new ArgumentException("Invalid LOD0 mesh range");
            var list=new List<PreviewMesh>();int vertices=0,indices=0;
            for(int i=first;i<first+count;i++){
                var m=file.Meshes[i];
                var decl=file.VertexDeclarations[i].VertexElements.Where(e=>e.Usage==0&&e.UsageIndex==0).ToArray();
                if(decl.Length!=1)throw new ArgumentException($"Mesh {i}: missing/ambiguous position declaration");
                var e=decl[0];int stream=e.Stream;
                if(stream>=m.VertexStreamCount||stream>=m.VertexBufferStride.Length||stream>=m.VertexBufferOffset.Length)throw new ArgumentException("Invalid vertex stream");
                vertices=checked(vertices+m.VertexCount);indices=checked(indices+(int)m.IndexCount);
                if(vertices>MeshGeometry.MaxVertices||indices>MeshGeometry.MaxIndices)throw new ArgumentException("Preview size limit exceeded");
                var points=MeshGeometry.DecodePositions(vb,m.VertexBufferOffset[stream],m.VertexBufferStride[stream],e.Offset,m.VertexCount,e.Type);
                var faces=MeshGeometry.DecodeIndices(ib,2L*m.StartIndex,checked((int)m.IndexCount),points.Length);
                string material=m.MaterialIndex<file.MaterialNameOffsets.Length?MeshClassification.ReadString(file.Strings,file.MaterialNameOffsets[m.MaterialIndex]):"";
                list.Add(new(i,points,faces,material,MeshDetails(file,i)));
            }
            BuildDrawResearch(file);
            PrepareLiftRegions(file);
            meshParts=list.ToArray();loadedPath=path;loadedAlternative=explicitChoice&&path!=searchedPath;meshStatus=$"LOD0 main meshes: {list.Count} | vertices: {vertices} | triangles: {indices/3}";
    }
    void DrawMeshClassification(){
        ImGui.Separator();
        ImGui.TextWrapped(T("材質名稱只是分類線索；所有 Mesh 預設停用變形。確認布料後選 Cloth 並啟用。身體、硬質、未知與候選皆不變形。","Material names are hints only. All meshes start disabled. Confirm cloth, select Cloth and enable. Other roles stay rigid."));
        ImGui.Checkbox(T("顯示 Submesh / 骨骼表","Show submesh / bone palette"),ref meshDetails);
        ImGui.SameLine();ImGui.Checkbox(T("顯示固定點","Show anchors"),ref meshMask);
        if(ImGui.Button(T("重設所有分類","Reset all classifications")))foreach(var p in meshParts){p.Role=p.Suggested;p.Enabled=false;p.FixedFraction=.2f;}
        foreach(var p in meshParts){
            ImGui.PushID(p.Id);
            ImGui.TextUnformatted($"Mesh {p.Id} | {DescribeRole(p.Role)}");
            ImGui.TextWrapped("Material: "+(p.Material.Length==0?"(unknown)":p.Material));
            ImGui.TextUnformatted("Suggested: "+DescribeRole(p.Suggested));
            foreach(var r in Enum.GetValues<MeshRole>()){
                if(r!=MeshRole.Unknown)ImGui.SameLine();
                if(ImGui.RadioButton(r.ToString(),p.Role==r)&&p.Role!=r){p.Role=r;p.Enabled=false;}
            }
            if(p.Role==MeshRole.Cloth){
                ImGui.Checkbox(T("確認並允許預覽變形","Confirm and enable preview deformation"),ref p.Enabled);
                ImGui.SliderFloat(T("上方固定比例","Top fixed fraction"),ref p.FixedFraction,0,.95f);
            }
            ImGui.TextUnformatted($"Movable: {p.Movable} | Protected: {p.Points.Length-p.Movable}");
            if(meshDetails)foreach(var detail in p.Details)ImGui.TextWrapped(detail);
            ImGui.Separator();ImGui.PopID();
        }
        ImGui.TextUnformatted($"Total movable: {meshParts.Sum(p=>p.Movable)} / {meshParts.Sum(p=>p.Points.Length)}");
    }
    void DrawMeshPreview(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("1. 衣物來源","1. Garment source"));
        if(developerMode||meshParts.Length==0||ImGui.CollapsingHeader(T("更換衣物來源","Change garment source"))){
        ImGui.TextWrapped(T("讀取原版或手動匯入的本機 MDL；非即時渲染網格，未套用動畫或材質可見性。","Vanilla or manually imported local MDL; not live render mesh, animation or material visibility."));
        string[] slots=["Head","Top","Hands","Legs","Feet"];
        DrawWornDetect();
        for(int i=0;i<slots.Length;i++){if(i>0)ImGui.SameLine();if(ImGui.RadioButton(slots[i]+"##mesh",meshSlot==i)&&meshSlot!=i){meshSlot=i;meshParts=[];meshSelection=-1;meshCandidates=[];searchedPath="";loadedPath="";mdlPath="";resourceSample=null;resourceStatus="Slot changed; sample again";prefixStatus="Not compared";}}
        if(developerMode||ImGui.CollapsingHeader(T("實際裝備資源（原版）","Actual equipment resource (vanilla)")))DrawMeshResource();
        if(ImGui.Button(T("讀取目前裝備路徑","Read equipment path"))){
            meshParts=[];meshSelection=-1;mdlPath="";meshCandidates=[];searchedPath="";loadedPath="";
            if(client.IsLoggedIn&&GarmentSourceAddress() is {} address){var path=SkeletonProbe.VanillaEquipmentPath(address,meshSlot,out meshStatus);if(path!=null)mdlPath=path;}
            else meshStatus="No local player";
        }
        if(ImGui.InputText("MDL path",ref mdlPath,256)){meshParts=[];meshCandidates=[];searchedPath="";loadedPath="";meshStatus="Path changed; load again";}
        if(ImGui.Button(T("載入原版 Mesh","Load vanilla mesh")))LoadMesh();
        ImGui.SameLine();if(ImGui.Button(T("清除","Clear"))){meshParts=[];meshCandidates=[];searchedPath="";loadedPath="";meshStatus="Cleared";meshSelection=-1;}
        DrawLocalModel();
        ImGui.TextWrapped(meshStatus);
        if(searchedPath.Length>0)ImGui.TextWrapped("Requested: "+searchedPath);
        if(meshCandidates.Length>0){
            ImGui.TextWrapped(T("候選模型（不代表遊戲實際使用的種族回退）","Existing candidates (not verified client fallback)"));
            foreach(var candidate in meshCandidates){
                string label=candidate.Split('/').Last();
                if(ImGui.Button(label+"##candidate"))LoadMesh(candidate);
            }
        }
        }
        if(loadedPath.Length>0)ImGui.TextWrapped((loadedLocalModel!=null?"Local source: "+localLabel+" | ":loadedAlternative?"Alternate preview: ":"Vanilla loaded: ")+loadedPath);
        if(meshParts.Length==0||loadedPath.Length==0){if(garment!=null)ResetGarmentPreview();return;}
        if(!developerMode){DrawStaticLift();return;}
        if(ImGui.RadioButton(T("全部 Mesh","All meshes"),meshSelection==-1))meshSelection=-1;
        foreach(var part in meshParts){if(ImGui.RadioButton($"Mesh {part.Id}: {part.Points.Length} v / {part.Indices.Length/3} tri",meshSelection==part.Id))meshSelection=part.Id;}
        DrawStaticLift();
        DrawBufferResearch();
        DrawMeshClassification();
        string[] modes=[T("原形","Rest"),T("波浪","Wave"),T("上提","Lift"),T("膨脹","Expand")];
        for(int i=0;i<modes.Length;i++){if(i>0)ImGui.SameLine();if(ImGui.RadioButton(modes[i]+"##meshMode",meshMode==i))meshMode=i;}
        ImGui.SliderFloat(T("預覽幅度 (m)","Preview amplitude (m)"),ref meshAmplitude,0,.3f);
        ImGui.SliderFloat(T("預覽旋轉","View rotation"),ref meshYaw,-MathF.PI,MathF.PI);
        ImGui.Checkbox(T("動畫波浪","Animate wave"),ref meshAnimate);ImGui.SameLine();ImGui.Checkbox(T("原形對照","Rest overlay"),ref meshGhost);
        var parts=meshParts.Where(p=>meshSelection==-1||p.Id==meshSelection).ToArray();
        var all=parts.SelectMany(p=>p.Points).ToArray();
        var lo=all[0];var hi=lo;foreach(var p in all){lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);}
        var center=(lo+hi)*.5f;var radius=Math.Max(.05f,(hi-lo).Length()*.5f+meshAmplitude);
        var size=new Vector2(Math.Max(100,ImGui.GetContentRegionAvail().X),300);
        var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();
        dl.AddRectFilled(top,top+size,0xFF202027);
        float scale=Math.Min(size.X,size.Y)*.46f/radius,phase=meshAnimate?(float)(clock.Elapsed.TotalSeconds%100)*4:0;
        var rot=Quaternion.CreateFromAxisAngle(Vector3.UnitY,meshYaw);
        Vector2 Project(Vector3 p){var q=Vector3.Transform(p-center,rot);return top+size*.5f+new Vector2(q.X,-q.Y)*scale;}
        int total=parts.Sum(p=>p.Indices.Length/3);int step=Math.Max(1,(total+3999)/4000);
        foreach(var part in parts){
            var original=part.Points.Select(Project).ToArray();
            var changed=part.Points.Select(p=>Project(MeshClassification.Preview(p,part.Role,part.Enabled,part.Low,part.High,part.FixedFraction,meshAmplitude,meshMode,phase))).ToArray();
            uint color=part.Role switch{MeshRole.Body=>0xFFF0A860,MeshRole.Rigid=>0xFF54C9F0,MeshRole.Cloth=>0xFF69D5A4,MeshRole.EquipmentCandidate=>0xFFBFA2F5,_=>0xFF999999};
            void Triangle(Vector2[] a,int i,uint col){var x=a[part.Indices[i]];var y=a[part.Indices[i+1]];var z=a[part.Indices[i+2]];dl.AddLine(x,y,col,1);dl.AddLine(y,z,col,1);dl.AddLine(z,x,col,1);}
            for(int i=0;i<part.Indices.Length;i+=3*step){if(meshGhost&&meshMode!=0&&part.Role==MeshRole.Cloth&&part.Enabled)Triangle(original,i,0x665F6069);Triangle(changed,i,color);}
            if(meshMask&&part.Role==MeshRole.Cloth&&part.Enabled){int stride=Math.Max(1,(part.Points.Length+1499)/1500);for(int i=0;i<part.Points.Length;i+=stride)if(MeshClassification.Weight(part.Points[i].Y,part.Low,part.High,part.FixedFraction)==0)dl.AddCircleFilled(original[i],2,0xFF54C9F0);}
        }
        ImGui.Dummy(size);
        ImGui.TextUnformatted($"Preview triangle stride: {step} | {(step==1?"full":"sampled")} wireframe");
        ImGui.TextWrapped(T("變形僅為幾何測試，非 XPBD；關閉視窗不影響遊戲衣服。","Deformation is geometric debug only, not XPBD. Game clothing is untouched."));
    }
}
