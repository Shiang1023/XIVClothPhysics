using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    sealed record PreviewMesh(int Id,Vector3[] Points,int[] Indices);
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
        loadedPath="";loadedAlternative=false;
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
            var file=data.GetFile<MdlFile>(path);
            if(file==null)throw new ArgumentException("Existing MDL could not be loaded");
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
                list.Add(new(i,points,faces));
            }
            meshParts=list.ToArray();loadedPath=path;loadedAlternative=explicitChoice&&path!=searchedPath;meshStatus=$"LOD0 main meshes: {list.Count} | vertices: {vertices} | triangles: {indices/3}";
        }catch(Exception ex){meshStatus=ex.GetType().Name+": "+ex.Message;}
    }
    void DrawMeshPreview(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("V0.5M-B 原版 Mesh 實驗","V0.5M-B vanilla mesh experiment"));
        ImGui.TextWrapped(T("唯讀原版 MDL，非目前遊戲渲染網格；未套用動畫、幻化替換 MOD 或材質可見性。","Vanilla MDL only, not live render mesh; no animation, mod replacement or material visibility."));
        string[] slots=["Head","Top","Hands","Legs","Feet"];
        for(int i=0;i<slots.Length;i++){if(i>0)ImGui.SameLine();if(ImGui.RadioButton(slots[i]+"##mesh",meshSlot==i)&&meshSlot!=i){meshSlot=i;resourceSample=null;resourceStatus="Slot changed; sample again";prefixStatus="Not compared";}}
        DrawMeshResource();
        if(ImGui.Button(T("讀取目前裝備路徑","Read equipment path"))){
            meshParts=[];meshSelection=-1;mdlPath="";meshCandidates=[];searchedPath="";loadedPath="";
            if(client.IsLoggedIn&&objects.LocalPlayer is {} player){var path=SkeletonProbe.VanillaEquipmentPath(player.Address,meshSlot,out meshStatus);if(path!=null)mdlPath=path;}
            else meshStatus="No local player";
        }
        if(ImGui.InputText("MDL path",ref mdlPath,256)){meshParts=[];meshCandidates=[];searchedPath="";loadedPath="";meshStatus="Path changed; load again";}
        if(ImGui.Button(T("載入原版 Mesh","Load vanilla mesh")))LoadMesh();
        ImGui.SameLine();if(ImGui.Button(T("清除","Clear"))){meshParts=[];meshCandidates=[];searchedPath="";loadedPath="";meshStatus="Cleared";meshSelection=-1;}
        ImGui.TextWrapped(meshStatus);
        if(searchedPath.Length>0)ImGui.TextWrapped("Requested: "+searchedPath);
        if(meshCandidates.Length>0){
            ImGui.TextWrapped(T("候選模型（不代表遊戲實際使用的種族回退）","Existing candidates (not verified client fallback)"));
            foreach(var candidate in meshCandidates){
                string label=candidate.Split('/').Last();
                if(ImGui.Button(label+"##candidate"))LoadMesh(candidate);
            }
        }
        if(loadedPath.Length>0)ImGui.TextWrapped((loadedAlternative?"Alternate preview: ":"Loaded: ")+loadedPath);
        if(meshParts.Length==0)return;
        if(ImGui.RadioButton(T("全部 Mesh","All meshes"),meshSelection==-1))meshSelection=-1;
        foreach(var part in meshParts){if(ImGui.RadioButton($"Mesh {part.Id}: {part.Points.Length} v / {part.Indices.Length/3} tri",meshSelection==part.Id))meshSelection=part.Id;}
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
            var changed=part.Points.Select(p=>Project(MeshGeometry.Deform(p,lo.Y,hi.Y,meshAmplitude,meshMode,phase))).ToArray();
            uint color=meshColors[part.Id%meshColors.Length];
            void Triangle(Vector2[] a,int i,uint col){var x=a[part.Indices[i]];var y=a[part.Indices[i+1]];var z=a[part.Indices[i+2]];dl.AddLine(x,y,col,1);dl.AddLine(y,z,col,1);dl.AddLine(z,x,col,1);}
            for(int i=0;i<part.Indices.Length;i+=3*step){if(meshGhost&&meshMode!=0)Triangle(original,i,0x665F6069);Triangle(changed,i,color);}
        }
        ImGui.Dummy(size);
        ImGui.TextUnformatted($"Preview triangle stride: {step} | {(step==1?"full":"sampled")} wireframe");
        ImGui.TextWrapped(T("變形僅為幾何測試，非 XPBD；關閉視窗不影響遊戲衣服。","Deformation is geometric debug only, not XPBD. Game clothing is untouched."));
    }
}
