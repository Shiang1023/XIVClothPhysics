using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    sealed class LiftMesh(int lod,int meshId,int materialIndex,Vector3[] points,int[] indices,string material,int type,int stream,int stride,int positionOffset,int vertexOffset){
        public int Lod=lod,MeshId=meshId,MaterialIndex=materialIndex;
        public Vector3[] Points=points;
        public int[] Indices=indices;
        public string Material=material;
        public int Type=type,Stream=stream,Stride=stride,PositionOffset=positionOffset,VertexOffset=vertexOffset;
        public bool[] SelectedFaces=new bool[indices.Length/3];
        public int[][] Neighbors=TriangleRegions.BuildAdjacency(indices);
        public Vector3[] Normals=TriangleRegions.FaceNormals(points,indices);
        public MeshRole Role=MeshClassification.Suggest(material);
        public bool AllowUnknown;
        public string[] SkinPalette=[];
        public GarmentSkinning.Influence[][] SkinWeights=[];
        public string SkinStatus="Not supported for this mesh";
        public bool[] AutoBody=[];public bool[] AutoHanging=[];public bool[] AutoLegDriven=[];
        public string AutoStatus="";
        public bool CanSelect=>Role is MeshRole.EquipmentCandidate or MeshRole.Cloth || (Role==MeshRole.Unknown&&AllowUnknown);
        public int SelectedFaceCount=>SelectedFaces.Count(x=>x);
        public bool[] VertexMask()=>TriangleRegions.BuildInteriorVertexMask(Points.Length,Indices,SelectedFaces);
    }
    sealed class LiftLod(int index,int firstMeshId,int meshCount,LiftMesh[] meshes){public int Index=index,FirstMeshId=firstMeshId,MeshCount=meshCount;public LiftMesh[] Meshes=meshes;}
    LiftLod[] liftLods=[];
    string liftFileHash="",liftStatus="Not exported";
    float liftAmount=.10f,liftYaw,liftPitch,liftAngle=30;
    bool liftConsent,liftIsolate,liftErase;
    int liftLod,liftMesh=-1,liftSeed=-1;
    void ResetLiftRegions(){GpuRestore(T("載入了其他模型","another model was loaded"));bodyAutoLegs=null;autoLegsStatus="";ResetGarmentPreview();liftLods=[];liftFileHash="";liftLod=0;liftMesh=-1;liftSeed=-1;liftConsent=false;liftStatus="Not exported";}
    void PrepareLiftRegions(MdlFile file){
        ResetLiftRegions();
        loadedVertexBufferSizes=file.FileHeader.VertexBufferSize.ToArray();loadedIndexBufferSizes=file.FileHeader.IndexBufferSize.ToArray();
        RememberLodVertexData(file);
        try{
            var result=BuildLiftLods(file,out int totalFaces);int lodCount=result.Count;
            if(totalFaces==0)throw new ArgumentException("No supported indexed position meshes in any LOD");
            liftLods=result.ToArray();liftFileHash=DrawCorrelation.IndexFingerprint(file.Data);
            liftStatus=$"Loaded {lodCount} LODs / {result.Sum(x=>x.Meshes.Length)} supported meshes / {totalFaces} faces. All masks empty.";
            liftMesh=liftLods.SelectMany(x=>x.Meshes).Select(x=>(int?)x.MeshId).FirstOrDefault()??-1;
            AutoSegmentLoaded();
        }catch(Exception ex){liftStatus="Face analysis failed: "+ex.Message;}
    }
    // 0.5.71: mesh/skin extraction without touching the loaded-model state, so
    // a second model (the worn legs, for a top's body collision) can be read.
    List<LiftLod> BuildLiftLods(MdlFile file,out int totalFaces){
        var h=file.FileHeader;int lodCount=Math.Min((int)h.LodCount,Math.Min(file.Lods.Length,3));
        if(lodCount<1||file.Meshes.Length<1||file.Meshes.Length>512)throw new ArgumentException("Unsupported MDL LOD/mesh count");
        var result=new List<LiftLod>();totalFaces=0;
        for(int l=0;l<lodCount;l++){
            var lod=file.Lods[l];int first=lod.MeshIndex,count=lod.MeshCount;
            if(count<0||count>128||first<0||first+count>file.Meshes.Length||first+count>file.VertexDeclarations.Length)
                throw new ArgumentException($"LOD{l}: invalid mesh range");
            var meshes=new List<LiftMesh>();
            var vb=file.Data.AsSpan(checked((int)h.VertexOffset[l]),checked((int)h.VertexBufferSize[l]));
            var ib=file.Data.AsSpan(checked((int)h.IndexOffset[l]),checked((int)h.IndexBufferSize[l]));
            for(int id=first;id<first+count;id++){
                var m=file.Meshes[id];
                if(m.VertexCount<1||m.IndexCount<3||m.IndexCount%3!=0||m.IndexCount>MeshGeometry.MaxIndices)
                continue;
                var decl=file.VertexDeclarations[id].VertexElements.Where(e=>e.Usage==0&&e.UsageIndex==0).ToArray();
                if(decl.Length!=1)continue;
                var e=decl[0];int stream=e.Stream;
                if(stream>=m.VertexStreamCount||stream>=m.VertexBufferStride.Length||stream>=m.VertexBufferOffset.Length||
                   (e.Type!=2&&e.Type!=14))continue;
                int stride=m.VertexBufferStride[stream],vertexOffset=checked((int)m.VertexBufferOffset[stream]);
                var points=MeshGeometry.DecodePositions(vb,vertexOffset,stride,e.Offset,checked((int)m.VertexCount),e.Type);
                var indices=MeshGeometry.DecodeIndices(ib,2L*m.StartIndex,checked((int)m.IndexCount),points.Length);
                string material=m.MaterialIndex<file.MaterialNameOffsets.Length?MeshClassification.ReadString(file.Strings,file.MaterialNameOffsets[m.MaterialIndex]):"";
                totalFaces=checked(totalFaces+indices.Length/3);
                if(totalFaces>300000)throw new ArgumentException("Face selection limit exceeded");
                var part=new LiftMesh(l,id,m.MaterialIndex,points,indices,material,e.Type,stream,stride,e.Offset,vertexOffset);
                ReadLiftSkin(file,part);meshes.Add(part);
            }
            result.Add(new(l,first,count,meshes.ToArray()));
        }
        return result;
    }
    void DrawStaticLift(){
        ImGui.Separator();
        ImGui.TextUnformatted(T("2. 選擇布料","2. Select cloth"));
        if(garment!=null&&!developerMode)ImGui.Checkbox(T("重新選取布料","Edit cloth selection"),ref editClothSelection);
        if(loadedPath.Length==0){ImGui.TextUnformatted(T("先讀取實際渲染資源，再預覽該資源的原版 MDL。","Inspect a render resource, then preview its named vanilla MDL."));return;}
        if(developerMode)ImGui.TextWrapped(T("逐 Mesh / LOD 選取。材質只作提示；皮膚 Mesh 鎖定。選取模式下左鍵點面加入，切換擦除模式後左鍵點面移除；擴張每次只增加一圈共邊且法線角度符合門檻的面。","Select per mesh and LOD. Material is a hint; body meshes stay locked. Left-click to add faces; switch to erase mode and left-click to remove. Grow adds one edge-adjacent ring within the normal-angle threshold."));
        if(liftLods.Length==0){ImGui.TextWrapped(liftStatus);return;}
        bool showSelection=developerMode||garment==null||editClothSelection;
        if(showSelection)for(int l=0;l<liftLods.Length;l++){if(l>0)ImGui.SameLine();if(ImGui.RadioButton($"LOD{l} ({liftLods[l].Meshes.Sum(m=>m.SelectedFaceCount)} faces)##b72lod",liftLod==l)){liftLod=l;liftSeed=-1;liftConsent=false;}}
        var currentLod=liftLods[liftLod];
        if(currentLod.Meshes.Length==0){ImGui.TextWrapped(T("此 LOD 沒有支援的可選 Mesh；請切換其他 LOD。","No supported selectable mesh in this LOD; choose another."));return;}
        if(showSelection)foreach(var part in currentLod.Meshes){
            ImGui.PushID(part.MeshId);
            string label=$"Mesh {part.MeshId} | {part.Points.Length} v | {part.Indices.Length/3} tri | {part.Role}";
            if(ImGui.RadioButton(label,liftMesh==part.MeshId)){liftMesh=part.MeshId;liftSeed=-1;liftConsent=false;}
            ImGui.PopID();
        }
        var current=currentLod.Meshes.FirstOrDefault(m=>m.MeshId==liftMesh)??currentLod.Meshes[0];
        if(liftMesh!=current.MeshId)liftMesh=current.MeshId;
        if(showSelection){
        if(current.Role==MeshRole.Unknown){
            if(ImGui.Checkbox(T("允許選取未知材質（我已確認不是皮膚）","Allow unknown material (I confirmed it is not skin)"),ref current.AllowUnknown))liftConsent=false;
        }else ImGui.TextWrapped("Material: "+current.Material+" | "+current.Role);
        if(current.Role==MeshRole.Body||current.Role==MeshRole.Rigid)
            ImGui.TextWrapped(T("此 Mesh 依材質規則鎖定，不能匯出變形。","This mesh is locked by material classification and cannot be exported."));
        else if(!current.CanSelect)ImGui.TextWrapped(T("先確認此未知材質不是皮膚，再允許手動選取。","Confirm this unknown material is not skin before enabling selection."));
        if(current.Role!=MeshRole.Body&&current.SkinWeights.Length==current.Points.Length){
            if(ImGui.Button(T("自動辨識布料（依裙骨權重）","Auto-detect cloth (skirt-bone weights)"))){AutoSegment(current,true);liftConsent=false;liftSeed=-1;}
            ImGui.SameLine();
        }
        if(ImGui.Button(T("選取整個目前 Mesh","Select entire current mesh"))&&current.Role==MeshRole.EquipmentCandidate){Array.Fill(current.SelectedFaces,true);liftConsent=false;liftSeed=-1;}
        if(current.AutoStatus.Length>0)ImGui.TextWrapped(current.AutoStatus);
        if(current.Role!=MeshRole.Body&&current.SkinWeights.Length==current.Points.Length){
            // Semi-automatic correction: drag until only the skirt stays green.
            bool resplit=ImGui.SliderFloat(T("布料門檻：裙骨權重至少","Cloth threshold: skirt-bone weight at least"),ref splitThreshold,.02f,.9f,"%.2f");
            resplit|=ImGui.SliderFloat(T("碰撞體門檻：腿部權重至少","Collider threshold: leg weight at least"),ref splitLegThreshold,.05f,.9f,"%.2f");
            if(resplit){splitThreshold=Math.Clamp(splitThreshold,.02f,.9f);splitLegThreshold=Math.Clamp(splitLegThreshold,.05f,.9f);AutoSegment(current,true);liftConsent=false;liftSeed=-1;}
            ImGui.TextWrapped(T("安全褲還被選到時，把「布料門檻」往右拉；裙子被切掉時往左拉。綠色＝布料。","If shorts are still selected, raise the cloth threshold; if skirt parts drop out, lower it. Green = cloth."));
        }
        ImGui.TextWrapped(T("一鍵選取只允許裝備材質候選；請確認這個 Mesh 全部是布料。","Whole mesh selection only for equipment-material candidates; review all geometry."));
        if(developerMode||ImGui.CollapsingHeader(T("手動選面與靜態測試","Manual face selection and static test"))){
        if(ImGui.RadioButton(T("選取面","Paint add"),!liftErase))liftErase=false;ImGui.SameLine();if(ImGui.RadioButton(T("擦除面","Paint erase"),liftErase))liftErase=true;
        if(ImGui.Button(T("清除目前 Mesh 選面","Clear this mesh"))) {Array.Clear(current.SelectedFaces);liftSeed=-1;liftConsent=false;}
        ImGui.SameLine();if(ImGui.Button(T("擴張一圈","Grow one ring"))&&current.CanSelect){current.SelectedFaces=TriangleRegions.GrowOneRing(current.SelectedFaces,current.Neighbors,current.Normals,liftAngle);liftConsent=false;}
        ImGui.SliderFloat(T("表面角度門檻","Surface angle threshold"),ref liftAngle,5,85,"%.0f deg");
        if(ImGui.SliderFloat(T("裙擺上提 (m)","Hem lift (m)"),ref liftAmount,.02f,.15f))liftConsent=false;
        ImGui.SliderFloat(T("水平旋轉","Horizontal view"),ref liftYaw,-MathF.PI,MathF.PI);
        ImGui.SliderFloat(T("垂直旋轉","Vertical view"),ref liftPitch,-1.45f,1.45f);
        ImGui.Checkbox(T("只顯示已選取面","Isolate selected faces"),ref liftIsolate);
        }
        var p=current.Points;var lo=p[0];var hi=p[0];foreach(var v in p){lo=Vector3.Min(lo,v);hi=Vector3.Max(hi,v);}
        var center=(lo+hi)*.5f;var radius=Math.Max(.05f,(hi-lo).Length()*.5f+liftAmount);
        var size=new Vector2(Math.Max(120,ImGui.GetContentRegionAvail().X),300);
        var top=ImGui.GetCursorScreenPos();var dl=ImGui.GetWindowDrawList();dl.AddRectFilled(top,top+size,0xFF202027);
        float scale=Math.Min(size.X,size.Y)*.46f/radius;
        var rot=Quaternion.CreateFromYawPitchRoll(liftYaw,liftPitch,0);
        var screen=new Vector2[p.Length];var depth=new float[p.Length];
        for(int i=0;i<p.Length;i++){var q=Vector3.Transform(p[i]-center,rot);screen[i]=top+size*.5f+new Vector2(q.X,-q.Y)*scale;depth[i]=q.Z;}
        bool[] mask=current.VertexMask();int movable=mask.Count(x=>x),boundary=current.Points.Length==0?0:current.SelectedFaces.SelectMany((selected,f)=>selected?current.Indices.Skip(f*3).Take(3):Array.Empty<int>()).Distinct().Count()-movable;
        float low=movable>0?p.Where((v,i)=>mask[i]).Min(v=>v.Y):p.Min(v=>v.Y),high=movable>0?p.Where((v,i)=>mask[i]).Max(v=>v.Y):p.Max(v=>v.Y);
        var moved=new Vector3[p.Length];
        for(int i=0;i<p.Length;i++){float w=mask[i]?MeshClassification.Weight(p[i].Y,low,high,.2f):0;moved[i]=p[i]+new Vector3(0,liftAmount*w,0);}
        var movedScreen=moved.Select(v=>{var q=Vector3.Transform(v-center,rot);return top+size*.5f+new Vector2(q.X,-q.Y)*scale;}).ToArray();
        int faces=current.Indices.Length/3,drawStep=Math.Max(1,(faces+19999)/20000);
        foreach(int f in Enumerable.Range(0,faces).Where(f=>f%drawStep==0).OrderBy(f=>(depth[current.Indices[f*3]]+depth[current.Indices[f*3+1]]+depth[current.Indices[f*3+2]])/3f)){
            if(liftIsolate&&!current.SelectedFaces[f])continue;
            int k=f*3,a=current.Indices[k],b=current.Indices[k+1],c=current.Indices[k+2];
            var x=current.SelectedFaces[f]?movedScreen[a]:screen[a];var y=current.SelectedFaces[f]?movedScreen[b]:screen[b];var z=current.SelectedFaces[f]?movedScreen[c]:screen[c];
            uint fill=current.SelectedFaces[f]?0x8848B98Au:0x332F343Bu,edge=current.SelectedFaces[f]?0xFF69D5A4u:0xFF858B93u;
            dl.AddTriangleFilled(x,y,z,fill);dl.AddTriangle(x,y,z,edge,1);
            if(f==liftSeed)dl.AddTriangle(x,y,z,0xFFFFFF40,2);
        }
        if(current.CanSelect&&ImGui.IsMouseHoveringRect(top,top+size)&&ImGui.IsMouseClicked(ImGuiMouseButton.Left)){
            int face=TriangleRegions.HitTest(screen,depth,current.Indices,ImGui.GetMousePos());
            if(face>=0){current.SelectedFaces[face]=!liftErase;liftSeed=face;liftConsent=false;}
        }
        ImGui.Dummy(size);
        int reviewFaces=liftLods.Sum(l=>l.Meshes.Sum(m=>m.SelectedFaceCount));
        int selectedMeshes=liftLods.Sum(l=>l.Meshes.Count(m=>m.SelectedFaceCount>0));
        int selectedLods=liftLods.Count(l=>l.Meshes.Any(m=>m.SelectedFaceCount>0));
        ImGui.TextWrapped($"Selected faces: {reviewFaces} | meshes: {selectedMeshes} | LODs: {selectedLods}/{liftLods.Length}");
        ImGui.TextWrapped($"Current mesh: {current.SelectedFaceCount} faces | interior movable vertices: {movable} | shared boundary vertices locked: {boundary}");
        ImGui.TextWrapped(T("綠色=選取面及上提預覽，灰色=保護；共享邊界頂點固定。大網格可能抽樣繪製，但點選會檢查完整三角面。","Green=selected faces and lift preview; gray=protected. Shared boundary vertices stay fixed. Large meshes may be draw-sampled; picking checks all faces."));
        }else ImGui.TextWrapped($"LOD {current.Lod} | Mesh {current.MeshId} | {current.SelectedFaceCount} faces");
        DrawGarmentPhysics(current);
        if(!developerMode)return;
        int selectedFaces=liftLods.Sum(l=>l.Meshes.Sum(m=>m.SelectedFaceCount));
        ImGui.Checkbox(T("確認只選目標布料，沒有皮膚／安全褲／襪子","Confirm only target cloth; no skin/shorts/stockings"),ref liftConsent);
        if(loadedLocalModel!=null)ImGui.TextWrapped(T("本機 MOD 來源目前只開放預覽；尚未確認實際 Penumbra 資源完全相同，不可匯出覆蓋檔。","Imported MOD models are preview-only until live source identity is verified; static replacement export is disabled."));
        bool ready=selectedFaces>0&&liftConsent&&loadedLocalModel==null;
        if(ImGui.Button(T("產生原版面遮罩測試 MOD","Export vanilla face-mask test mod"))){
            if(ready){liftConsent=false;ExportStaticLift();}else liftStatus=loadedLocalModel!=null?"Local MOD preview only; export disabled":"Select faces and confirm the target cloth only";
        }
        ImGui.TextWrapped(liftStatus);
    }
    void ExportStaticLift(){
        liftStatus="Export failed";
        try{
            if(loadedLocalModel!=null)throw new InvalidOperationException("Imported local model export is disabled");
            if(loadedPath.Length==0||!client.IsLoggedIn||objects.LocalPlayer is not {} player)throw new InvalidOperationException("Load a vanilla equipment MDL first");
            var live=SkeletonProbe.SampleMeshResource(player.Address,meshSlot,out var sampleStatus);
            resourceSample=live;
            if(live==null||live.Name!=loadedPath||live.Slot!=meshSlot||live.ShapeMask!=0)throw new InvalidOperationException("Live resource mismatch or active shape keys: "+sampleStatus);
            var file=data.GetFile<MdlFile>(loadedPath)??throw new InvalidOperationException("Vanilla MDL unavailable");
            if(file.Data.Length>64*1024*1024||liftLods.Length==0||DrawCorrelation.IndexFingerprint(file.Data)!=liftFileHash)
                throw new InvalidOperationException("Source file changed; reload and review face selections");
            var h=file.FileHeader;
            if(live.Prefix.Length!=MeshResourceEvidence.PrefixSize||!MeshResourceEvidence.FilePrefix(file.Data,h.VertexDeclarationCount).SequenceEqual(live.Prefix))
                throw new InvalidOperationException("Vanilla metadata prefix mismatch");
            if(live.MaterialSamples.Length==0)throw new InvalidOperationException("Live material identity unavailable; no export");
            var targets=new List<LiftStream>();var regions=new List<FileStreamRange>();
            for(int l=0;l<liftLods.Length;l++){
                var lod=file.Lods[l];var selectedLod=liftLods[l];
                if(lod.MeshCount!=selectedLod.MeshCount||lod.MeshIndex!=selectedLod.FirstMeshId)
                    throw new InvalidOperationException($"LOD{l} mesh layout changed");
                if(h.VertexBufferSize[l]>0)regions.Add(new(h.VertexOffset[l],h.VertexBufferSize[l]));
                if(h.IndexBufferSize[l]>0)regions.Add(new(h.IndexOffset[l],h.IndexBufferSize[l]));
                foreach(var part in selectedLod.Meshes.Where(m=>m.SelectedFaceCount>0)){
                    if(!part.CanSelect||part.Role is MeshRole.Body or MeshRole.Rigid)throw new InvalidOperationException("Protected/unknown material selected");
                    var m=file.Meshes[part.MeshId];
                    if(m.MaterialIndex!=part.MaterialIndex||m.VertexCount!=part.Points.Length||m.IndexCount!=part.Indices.Length||
                       part.Stream>=m.VertexStreamCount||m.VertexBufferOffset[part.Stream]!=part.VertexOffset||m.VertexBufferStride[part.Stream]!=part.Stride)
                        throw new InvalidOperationException("Selected mesh identity changed");
                    var shader=live.MaterialSamples.FirstOrDefault(x=>x.Index==part.MaterialIndex);
                    if(shader==null||shader.Shader=="unknown"||shader.Shader.EndsWith("/skin.shpk",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Selected material shader is unknown or skin; no export");
                    var mask=part.VertexMask();if(!mask.Any(x=>x))throw new InvalidOperationException($"Mesh {part.MeshId}: all selected vertices are shared boundary; refine face selection");
                    targets.Add(new((long)h.VertexOffset[l]+m.VertexBufferOffset[part.Stream],part.Stride,part.PositionOffset,part.Points.Length,part.Type,mask));
                }
            }
            if(!StaticMeshLift.ValidDisjoint(regions,file.Data.Length))throw new InvalidOperationException("Overlapping MDL LOD buffer regions");
            var result=StaticMeshLift.Apply(file.Data,targets,liftAmount,.2f);
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"XIVClothPhysics","Research");
            Directory.CreateDirectory(folder);
            string tag=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6];
            string output=Path.Combine(folder,"B72-"+Path.GetFileNameWithoutExtension(loadedPath)+"-FaceMask-"+tag+".pmp"),temp=output+".tmp";
            try{
                using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create)){
                    void Write(string name,byte[] bytes){using var stream=zip.CreateEntry(name).Open();stream.Write(bytes);}
                    void Json(string name,object obj)=>Write(name,JsonSerializer.SerializeToUtf8Bytes(obj,new JsonSerializerOptions{WriteIndented=true}));
                    Json("meta.json",new {FileVersion=3,Name="XIVCloth B7.2 Face Mask "+tag,Author="Local test",Description="Local manually selected face-mask static lift; disable to restore. No live physics.",Version="0.5.8.0",Website="",ModTags=Array.Empty<string>()});
                    string relative="files/"+Path.GetFileName(loadedPath);
                    Json("default_mod.json",new {Name="Default",Description="",Files=new Dictionary<string,string>{{loadedPath,relative}},FileSwaps=new Dictionary<string,string>(),Manipulations=Array.Empty<object>()});
                    Write(relative,result.Data);
                }
                File.Move(temp,output);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            liftStatus=$"Exported {result.Changed} vertices / {result.ChangedBytes} bytes across {targets.Count} selected mesh/LOD streams; shared boundary and unselected vertices unchanged. "+output;
        }catch(Exception ex){liftStatus="Export failed: "+ex.Message;}
    }
}
