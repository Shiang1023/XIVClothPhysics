using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;
public sealed partial class Plugin {
    ClothRenderClip? c1Clip;
    double c1Started,c1LastSample;
    bool c1FreshStep;
    int c1Rebases,c1Skipped;
    string c1Status="No clip exported";
    void CancelC1(string reason){if(c1Clip!=null){c1Clip=null;c1Status=reason;}}
    bool WritebackReady(LiftMesh mesh,GarmentXpbd g)=>c1FreshStep&&garmentRun&&!garmentPureSkin&&!garmentPoseInterrupted&&garmentSkinPins&&garmentSyncPose&&
            garmentMotion==2&&garmentAppliedPose is { } pose&&pose.Render.Length==mesh.Points.Length&&
            pose.Nodes.Length==g.P.Length&&mesh.SelectedFaceCount>0&&
            ReferenceEquals(mesh,garmentSource)&&garmentStatus=="Running indexed garment XPBD preview";
    void DrawC1(LiftMesh mesh,GarmentXpbd g){
        bool ready=WritebackReady(mesh,g);
        if(c1Clip!=null){
            double now=clock.Elapsed.TotalSeconds;
            if(!garmentRun||garmentPureSkin||!garmentSkinPins||!garmentSyncPose||garmentMotion!=2){CancelC1("Clip cancelled: physics mode changed");}
            else if(now-c1Started>9.5){CancelC1("Clip timed out: insufficient valid frames");}
            else if(!ready){c1Skipped++;}
            else if(now-c1LastSample>=.05){
                try{
                    var applied=garmentAppliedPose!;
                    var nodes=new Vector3[g.P.Length];
                    for(int i=0;i<nodes.Length;i++)nodes[i]=Cloth.Local(g.P[i],garmentOrigin,garmentRotation);
                    c1Clip.Add((float)(now-c1Started),applied.Render,applied.Nodes,nodes,g.VertexToNode,applied.Pelvis);
                    c1LastSample=now;
                    if(c1Clip.Count==ClothRenderClip.FrameLimit){
                        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"XIVClothPhysics","Research");
                        Directory.CreateDirectory(folder);
                        var path=Path.Combine(folder,"C1-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]+".clothclip");
                        var temp=path+".tmp";
                        try{using(var fs=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))c1Clip.Write(fs);File.Move(temp,path);}
                        finally{if(File.Exists(temp))File.Delete(temp);}
                        c1Status=$"Exported 40 actual solver frames (rebases {c1Rebases}, skipped updates {c1Skipped}): "+path;c1Clip=null;
                    }
                }catch(Exception ex){CancelC1("Clip failed: "+ex.Message);}
            }
        }
        // 0.5.68: Brio skirt bones, racial deformation and the step-by-step P3
        // tools live under the advanced settings; publishing runs regardless.
        if(developerMode||(garmentAdvanced&&ImGui.CollapsingHeader(T("實際角色寫回（Brio 裙骨、種族修正、P3 分步工具）","Writing to the character (Brio skirt bones, racial deformation, P3 step tools)")))){
            DrawSkirtWrite(mesh,g,ready);
            DrawRacialDeformControls();
            DrawGpuVertexControls(mesh);
        }else{
            PublishSkirtWrite(mesh,g,ready);
            RefreshRacialDeform();
        }
        DrawWorldCloth(mesh,g);
        if(!garmentAdvanced)return;
        DrawSnapshot(mesh,g,ready);
        DrawC2();
        if(!ImGui.CollapsingHeader(T("C1 渲染連接驗證","C1 render bridge evidence")))return;
        if(c1Clip==null){
            if(!ready)ImGui.TextWrapped(T("需完整布料 Mesh、有效角色骨骼、動態固定點及姿勢同步；先啟動物理。","Requires whole cloth, valid actor bones, dynamic pins, pose sync and running physics."));
            if(ImGui.Button(T("錄製 40 幀物理渲染資料","Record 40 cloth render frames"))){
                if(ready)try{
                    var mask=mesh.VertexMask();
                    for(int i=0;i<mask.Length;i++)mask[i]&=!g.IsPinned(i);
                    c1Clip=new(mesh.Indices,mask);
                    c1Started=clock.Elapsed.TotalSeconds;c1LastSample=c1Started-.05;c1Rebases=c1Skipped=0;
                    c1Status="Recording; move the actor";
                }catch(Exception ex){c1Status="Cannot record: "+ex.Message;}
            }
        }else{
            ImGui.TextWrapped($"Recording {c1Clip.Count}/{ClothRenderClip.FrameLimit} frames | rebases {c1Rebases} | skipped updates {c1Skipped}");
            if(ImGui.Button(T("取消錄製","Cancel recording")))CancelC1("Cancelled");
        }
        ImGui.TextWrapped(c1Status);
        ImGui.TextWrapped(T("只輸出選定衣物的候選蒙皮與物理位置，保留固定頂點。供獨立 DX11 測試程式播放；不修改遊戲 GPU 或 Penumbra。","Exports candidate skin and physics positions for the selected garment; pinned vertices preserved. Standalone DX11 replay only, no game GPU or Penumbra changes."));
    }
}
