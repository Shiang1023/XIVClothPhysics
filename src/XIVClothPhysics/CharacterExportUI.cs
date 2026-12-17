using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Data.Files;
namespace XIVClothPhysics;

// 0.6.0: export the whole character (body, face, hair, tail/ears, equipment
// and accessories; no weapons) as one skinned FBX with textures, for Unity.
// Models, materials and textures are the files the game actually uses right
// now, Penumbra mods included; hidden parts and shape keys follow the live
// model, and equipment made for another race is reshaped like the game does.
public sealed partial class Plugin {
    bool exportRequested,exportCurrentPose,exportTextures=true;
    string exportStatus="",exportFolder="";
    Task? exportTask;
    void DrawCharacterExport(){
        if(!ImGui.CollapsingHeader(T("匯出整個角色（FBX，給 Unity 用）","Export the whole character (FBX, for Unity)")))return;
        ImGui.TextWrapped(T("匯出目前選擇的角色：身體、臉、髮型、尾巴／耳朵、裝備與飾品（不含武器），含骨架、權重與貼圖。用的是遊戲現在實際載入的檔案（包含 Penumbra 模組）。",
            "Exports the selected character: body, face, hair, tail/ears, equipment and accessories (no weapons), with skeleton, weights and textures, from the files the game uses right now (Penumbra mods included)."));
        ImGui.Checkbox(T("保留目前姿勢（關閉＝骨架原始姿勢，較適合 Unity 的 Humanoid）","Keep the current pose (off = the skeleton's reference pose, better for Unity Humanoid)"),ref exportCurrentPose);
        ImGui.Checkbox(T("匯出貼圖","Export textures"),ref exportTextures);
        bool busy=exportTask is {IsCompleted:false};
        if(busy)ImGui.TextUnformatted(T("匯出中…","Exporting..."));
        else if(ImGui.Button(T("匯出","Export"))){exportRequested=true;exportStatus=T("準備中…","Preparing...");}
        if(exportStatus.Length>0)ImGui.TextWrapped(exportStatus);
        if(exportFolder.Length>0){
            ImGui.TextWrapped(T("資料夾：","Folder: ")+exportFolder);
            if(ImGui.Button(T("複製資料夾路徑","Copy folder path")))ImGui.SetClipboardText(exportFolder);
        }
    }
    static string ResourceGamePath(string handleName){
        var n=handleName.Replace('\\','/');
        if(n.StartsWith('|')){int bar=n.IndexOf('|',1);if(bar>0)n=n[(bar+1)..];}
        return n;
    }
    // Framework thread: live snapshot (models, skeleton, Penumbra paths); the
    // file work runs in the background.
    void ProcessCharacterExport(){
        if(!exportRequested)return;
        exportRequested=false;
        try{
            if(exportTask is {IsCompleted:false})return;
            if(ResolveGarmentActor() is not {} actor)throw new InvalidOperationException(T("找不到角色","No actor"));
            var models=SkeletonProbe.SampleExportModels(actor.Key.Address,out var modelStatus)??throw new InvalidOperationException(modelStatus);
            var probe=new SkeletonProbe();probe.Sample(actor.Key.Address,includeSkin:true);
            if(probe.SkinReference.Length==0||probe.SkinCurrent.Length!=probe.SkinReference.Length)throw new InvalidOperationException(T("骨架讀取失敗：","Skeleton unavailable: ")+probe.Status+" | "+probe.SkinStatus);
            int race=SkeletonProbe.ActorRace(actor.Key.Address);
            Dictionary<string,string> resolve=new(StringComparer.OrdinalIgnoreCase);
            try{
                var dict=pi.GetIpcSubscriber<ushort[],Dictionary<string,HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5").InvokeFunc(new[]{(ushort)actor.Key.Index});
                if(dict is [{} d])foreach(var (actual,games) in d)if(games!=null)foreach(var g in games)resolve.TryAdd(g.Replace('\\','/').ToLowerInvariant(),actual);
            }catch{}
            string name=ExportGeometry.SafeName(actor.Name.Length>0?actor.Name:"Character");
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"XIVClothPhysics Export",$"{name} {DateTime.Now:yyyy-MM-dd HHmmss}");
            var reference=probe.SkinReference.ToArray();var current=probe.SkinCurrent.ToArray();
            bool pose=exportCurrentPose,textures=exportTextures;
            exportFolder="";exportStatus=T($"讀取 {models.Length} 個模型…",$"Reading {models.Length} models...");
            exportTask=Task.Run(()=>{
                try{
                    var report=ExportCharacter(folder,name,models,reference,current,race,resolve,pose,textures);
                    exportFolder=folder;exportStatus=report;
                }catch(Exception ex){exportStatus=T("匯出失敗：","Export failed: ")+ex.GetBaseException().Message;}
            });
        }catch(Exception ex){exportStatus=T("匯出失敗：","Export failed: ")+ex.GetBaseException().Message;}
    }
    byte[] ReadGameBytes(string gamePath,Dictionary<string,string> resolve){
        string actual=resolve.TryGetValue(gamePath.ToLowerInvariant(),out var a)?a:gamePath;
        if(Path.IsPathRooted(actual)){
            if(new DriveInfo(Path.GetPathRoot(actual)!).DriveType!=DriveType.Fixed)throw new InvalidOperationException("Mod file is not on a fixed drive");
            var info=new FileInfo(actual);
            if(info.Length>256L*1024*1024)throw new InvalidOperationException("File too large: "+actual);
            return File.ReadAllBytes(actual);
        }
        return data.GetFile(actual.Replace('\\','/').ToLowerInvariant())?.Data??throw new FileNotFoundException("Game file not found: "+actual);
    }
    MdlFile ReadExportModel(string gamePath,Dictionary<string,string> resolve){
        string actual=resolve.TryGetValue(gamePath.ToLowerInvariant(),out var a)?a:gamePath;
        if(Path.IsPathRooted(actual))return ReadModel(actual);
        return data.GetFile<LocalPreviewMdlFile>(actual.Replace('\\','/').ToLowerInvariant())??throw new FileNotFoundException("Game model not found: "+actual);
    }

    string ExportCharacter(string folder,string name,SkeletonProbe.ExportModelSample[] models,GarmentSkinning.BonePose[] reference,GarmentSkinning.BonePose[] current,
        int actorRace,Dictionary<string,string> resolve,bool pose,bool textures){
        Directory.CreateDirectory(folder);
        var notes=new List<string>();
        // Skeleton, parents first.
        var order=new List<int>();var placed=new bool[reference.Length];
        void Place(int i,int depth){
            if(placed[i])return;if(depth>1024)throw new ArgumentException("Cyclic skeleton");
            int p=reference[i].Parent;if(p>=0&&p<reference.Length)Place(p,depth+1);
            placed[i]=true;order.Add(i);
        }
        for(int i=0;i<reference.Length;i++)Place(i,0);
        var bind=GarmentSkinning.BindModel(reference);
        var newIndex=new int[reference.Length];for(int k=0;k<order.Count;k++)newIndex[order[k]]=k;
        var bones=new List<FbxBone>();
        foreach(int i in order){
            int parent=reference[i].Parent>=0&&reference[i].Parent<reference.Length?newIndex[reference[i].Parent]:-1;
            Vector3 t;Quaternion r;Vector3 s;
            if(pose){
                var cur=current[i];var g=CharacterFbx.Compose(cur.Position,cur.Rotation,cur.Scale);
                Matrix4x4? pg=null;
                if(reference[i].Parent>=0&&reference[i].Parent<current.Length){var pc=current[reference[i].Parent];pg=CharacterFbx.Compose(pc.Position,pc.Rotation,pc.Scale);}
                (t,r,s)=CharacterFbx.Local(g,pg);
            }else{t=reference[i].Position;r=reference[i].Rotation;s=reference[i].Scale;}
            bones.Add(new(reference[i].Name,parent,bind[i],t,r,s));
        }
        var boneNames=reference.Select(b=>b.Name).ToArray();
        string? Parent(string n){int i=Array.FindIndex(reference,b=>b.Name==n);return i>=0&&reference[i].Parent>=0&&reference[i].Parent<reference.Length?reference[reference[i].Parent].Name:null;}

        var meshes=new List<FbxMesh>();var materials=new List<FbxMaterial>();
        var materialIndex=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var textureFiles=new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase);
        int hiddenTotal=0,shapeTotal=0,texturesWritten=0,texturesDds=0;
        string? Texture(string gamePath){
            if(!textures)return null;
            if(textureFiles.TryGetValue(gamePath,out var done))return done;
            string? file=null;
            try{
                var bytes=ReadGameBytes(gamePath,resolve);var h=ExportFiles.ReadTexHeader(bytes);
                string baseName=ExportGeometry.SafeName(Path.GetFileNameWithoutExtension(gamePath));
                byte[]? rgba=null;
                if(h.Format==ExportFiles.Bgra8&&bytes.Length>=80+h.Width*h.Height*4)rgba=ImageExport.BgraToRgba(bytes.AsSpan(80,h.Width*h.Height*4));
                else try{
                    var tex=Path.IsPathRooted(resolve.GetValueOrDefault(gamePath.ToLowerInvariant(),gamePath))?null:data.GetFile<TexFile>(resolve.GetValueOrDefault(gamePath.ToLowerInvariant(),gamePath).ToLowerInvariant());
                    if(tex!=null&&tex.ImageData is {} img&&img.Length==h.Width*h.Height*4)rgba=ImageExport.BgraToRgba(img);
                }catch{}
                if(rgba!=null){file=baseName+".png";File.WriteAllBytes(Path.Combine(folder,file),ImageExport.Png(h.Width,h.Height,rgba));texturesWritten++;}
                else if(ExportFiles.BlockFormat(h.Format) is {} block){file=baseName+".dds";File.WriteAllBytes(Path.Combine(folder,file),ImageExport.Dds(h.Width,h.Height,h.Mips,block,bytes.AsSpan(80)));texturesWritten++;texturesDds++;}
                else notes.Add($"{Path.GetFileName(gamePath)}: format 0x{h.Format:X4} not exported");
            }catch(Exception ex){notes.Add($"{Path.GetFileName(gamePath)}: {ex.GetBaseException().Message}");}
            textureFiles[gamePath]=file;return file;
        }
        int Material(string materialPath){
            string key=materialPath.Length>0?materialPath:"default";
            if(materialIndex.TryGetValue(key,out int existing))return existing;
            string? diffuse=null,normal=null;var color=Vector3.One;
            if(materialPath.Length>0)try{
                var (_,list)=ExportFiles.ReadMaterial(ReadGameBytes(materialPath,resolve));
                foreach(var tex in list){
                    var role=ExportFiles.Role(tex);
                    var f=Texture(tex);
                    if(role==ExportFiles.TextureRole.Diffuse)diffuse??=f;else if(role==ExportFiles.TextureRole.Normal)normal??=f;
                }
                if(diffuse==null)color=new(.75f,.75f,.75f);   // hair/skin colours come from the character's customisation
            }catch(Exception ex){notes.Add($"{Path.GetFileName(materialPath)}: {ex.GetBaseException().Message}");}
            int index=materials.Count;
            materials.Add(new(ExportGeometry.SafeName(Path.GetFileNameWithoutExtension(key)),diffuse,normal,color));
            materialIndex[key]=index;return index;
        }

        foreach(var sample in models){
            string game=ResourceGamePath(sample.Name);
            if(game.Contains("/weapon/",StringComparison.OrdinalIgnoreCase)||!game.EndsWith(".mdl",StringComparison.OrdinalIgnoreCase))continue;
            try{
                var file=ReadExportModel(game,resolve);
                int modelRace=MdlRace(game);
                Dictionary<string,Matrix4x4>? deform=null;
                if(modelRace>0&&actorRace>0&&modelRace!=actorRace)try{
                    racialPbd??=RacialDeformer.Parse(data.GetFile("chara/xls/boneDeformer/human.pbd")?.Data??throw new InvalidOperationException("human.pbd not found"));
                    deform=racialPbd.Compose(modelRace,actorRace,boneNames,Parent,out _,true);
                }catch(Exception ex){notes.Add($"{Path.GetFileName(game)}: racial deformation skipped ({ex.GetBaseException().Message})");}
                var h=file.FileHeader;var lod=file.Lods[0];
                var vb=file.Data.AsSpan(checked((int)h.VertexOffset[0]),checked((int)h.VertexBufferSize[0]));
                var ib=file.Data.AsSpan(checked((int)h.IndexOffset[0]),checked((int)h.IndexBufferSize[0]));
                ExportFiles.ShapeTable? shapes=null;
                try{
                    var layout=LocalMdlMetadata.Locate(file.Data);
                    shapes=ExportFiles.ReadShapes(file.Data,layout.Header,layout.BoneEnd,file.Strings.Length,file.Meshes.Select(m=>m.StartIndex).ToHashSet());
                }catch{}
                if(shapes==null&&sample.ShapeMask!=0)notes.Add($"{Path.GetFileName(game)}: shape keys unreadable");
                string slotName=$"{sample.Slot:D2}_{ExportGeometry.SafeName(Path.GetFileNameWithoutExtension(game))}";
                for(int id=lod.MeshIndex;id<lod.MeshIndex+lod.MeshCount&&id<file.Meshes.Length;id++){
                    var m=file.Meshes[id];
                    if(m.VertexCount<1||m.IndexCount<3)continue;
                    var decl=file.VertexDeclarations[id].VertexElements;
                    var positionElements=decl.Where(e=>e.Usage==0&&e.UsageIndex==0&&e.Stream<m.VertexStreamCount).ToArray();
                    if(positionElements.Length==0)continue;
                    var pe=positionElements[0];
                    int count=m.VertexCount;
                    var points=MeshGeometry.DecodePositions(vb,m.VertexBufferOffset[pe.Stream],m.VertexBufferStride[pe.Stream],pe.Offset,count,pe.Type);
                    var indices=MeshGeometry.DecodeIndices(ib,2L*m.StartIndex,checked((int)m.IndexCount),count);
                    Vector3[]? normals=null;Vector2[]? uvs=null;
                    foreach(var e in decl){
                        if(e.Stream>=m.VertexStreamCount)continue;
                        try{
                            if(e.Usage==3&&e.UsageIndex==0&&normals==null)normals=ExportGeometry.Normals(ExportGeometry.DecodeElement(vb,m.VertexBufferOffset[e.Stream],m.VertexBufferStride[e.Stream],e.Offset,count,e.Type),e.Type);
                            if(e.Usage==4&&e.UsageIndex==0&&uvs==null)uvs=ExportGeometry.Uvs(ExportGeometry.DecodeElement(vb,m.VertexBufferOffset[e.Stream],m.VertexBufferStride[e.Stream],e.Offset,count,e.Type));
                        }catch(NotSupportedException){}
                    }
                    // Weights and palette.
                    GarmentSkinning.Influence[][]? weights=null;string[] palette=[];
                    try{
                        var w=decl.Where(e=>e.Usage==1).OrderBy(e=>e.UsageIndex).ToArray();var bi=decl.Where(e=>e.Usage==2).OrderBy(e=>e.UsageIndex).ToArray();
                        if(w.Length>0&&bi.Length>0&&m.BoneTableIndex<file.BoneTables.Length){
                            var table=file.BoneTables[m.BoneTableIndex];int n=Math.Min((int)table.BoneCount,table.BoneIndex.Length);
                            palette=table.BoneIndex.Take(n).Select(x=>x<file.BoneNameOffsets.Length?MeshClassification.ReadString(file.Strings,file.BoneNameOffsets[x]):"").ToArray();
                            weights=GarmentSkinning.DecodeElements(vb,count,
                                w.Select(e=>((long)m.VertexBufferOffset[e.Stream]+e.Offset,(int)m.VertexBufferStride[e.Stream],(int)e.Type)).ToArray(),
                                bi.Select(e=>((long)m.VertexBufferOffset[e.Stream]+e.Offset,(int)m.VertexBufferStride[e.Stream],(int)e.Type)).ToArray(),n);
                        }
                    }catch(Exception ex){notes.Add($"{Path.GetFileName(game)} mesh {id}: weights skipped ({ex.Message})");weights=null;}
                    // Shape keys enabled on the live model, then hidden submeshes.
                    if(shapes!=null&&sample.ShapeMask!=0)
                        for(int k=0;k<shapes.Shapes.Length&&k<32;k++){
                            if((sample.ShapeMask>>k&1)==0)continue;
                            var sh=shapes.Shapes[k];
                            for(int j=sh.MeshStart[0];j<sh.MeshStart[0]+sh.MeshCount[0]&&j<shapes.Meshes.Length;j++){
                                var sm=shapes.Meshes[j];if(sm.IndexOffset!=m.StartIndex)continue;
                                var values=Enumerable.Range((int)sm.ValueOffset,(int)sm.ValueCount).Select(v=>shapes.Values[v])
                                    .Select(v=>(v.Index>=indices.Length&&v.Index>=(int)m.StartIndex?v.Index-(int)m.StartIndex:(int)v.Index,(int)v.Vertex));
                                shapeTotal+=ExportGeometry.ApplyShape(indices,values,count);
                            }
                        }
                    var subs=new List<ExportGeometry.Submesh>();
                    for(int s=m.SubMeshIndex;s<m.SubMeshIndex+m.SubMeshCount&&s<file.Submeshes.Length;s++){
                        var sub=file.Submeshes[s];subs.Add(new((int)(sub.IndexOffset-m.StartIndex),(int)sub.IndexCount,sub.AttributeIndexMask));
                    }
                    var visible=ExportGeometry.VisibleTriangles(indices,subs,sample.AttributeMask,out int hidden);hiddenTotal+=hidden;
                    if(visible.Length==0)continue;
                    if(deform!=null&&weights!=null)try{points=RacialDeformer.KeepCoincident(points,GarmentSkinning.DeformBind(points,weights,palette,deform));}catch(ArgumentException){}
                    var keep=ExportGeometry.Compact(visible,count,out var compactIndices);
                    string materialPath=m.MaterialIndex<sample.Materials.Length&&sample.Materials[m.MaterialIndex]!="unknown"?ResourceGamePath(sample.Materials[m.MaterialIndex]):"";
                    int material=Material(materialPath);
                    meshes.Add(new($"{slotName}_m{id}",ExportGeometry.Pick(points,keep),normals!=null?ExportGeometry.Pick(normals,keep):null,uvs!=null?ExportGeometry.Pick(uvs,keep):null,
                        compactIndices,weights!=null?ExportGeometry.Pick(weights,keep):null,palette,material));
                }
            }catch(Exception ex){notes.Add($"{Path.GetFileName(game)}: {ex.GetBaseException().Message}");}
        }
        if(meshes.Count==0)throw new InvalidOperationException(T("沒有可匯出的模型：","Nothing to export: ")+string.Join(" | ",notes));
        var result=CharacterFbx.Build(meshes,bones,materials);
        File.WriteAllBytes(Path.Combine(folder,name+".fbx"),result.Bytes);
        string summary=T($"完成：{meshes.Count} 個網格、{bones.Count} 根骨頭、{materials.Count} 個材質、{texturesWritten} 張貼圖（DDS {texturesDds}）｜隱藏的部位 {hiddenTotal} 個三角面｜套用形狀鍵 {shapeTotal}",
            $"Done: {meshes.Count} meshes, {bones.Count} bones, {materials.Count} materials, {texturesWritten} textures (DDS {texturesDds}) | hidden parts {hiddenTotal} triangles | shape keys applied {shapeTotal}");
        if(result.MissingWeights>0)summary+=T($"｜{result.MissingWeights} 個權重找不到骨頭",$" | {result.MissingWeights} weights without a bone");
        File.WriteAllText(Path.Combine(folder,"export-log.txt"),summary+"\n"+string.Join("\n",notes));
        if(notes.Count>0)summary+=T($"｜{notes.Count} 則備註（見 export-log.txt）",$" | {notes.Count} notes (see export-log.txt)");
        return summary;
    }
}
