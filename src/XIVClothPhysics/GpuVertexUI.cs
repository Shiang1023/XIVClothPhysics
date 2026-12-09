using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;

// P3 (0.5.46): the real skirt follows the physics by rewriting its GPU vertex
// buffer instead of moving the 12 skirt bones. Bind-space position =
// original + inverse(blended skin transform) * (physics - skinned), so the
// game's own skinning puts each vertex where the solver has it.
public sealed partial class Plugin {
    readonly object gpuLock=new();
    GpuVertexSwap? gpuSwap;
    LiftMesh? gpuMesh;
    byte[][] loadedLodVertexData=[];
    byte[]? gpuPending;
    string gpuStatus="",gpuVerifyStatus="",gpuFollowStatus="";
    float gpuFlare=.05f;
    bool gpuPulse,gpuFollow,gpuStartedInGpose,gpuDrawRegistered;
    uint gpuZone;
    int gpuFollowFrames;

    void RememberLodVertexData(Lumina.Data.Files.MdlFile file){
        try{
            var h=file.FileHeader;int n=Math.Min((int)h.LodCount,3);
            loadedLodVertexData=Enumerable.Range(0,n).Select(l=>file.Data.AsSpan(checked((int)h.VertexOffset[l]),checked((int)h.VertexBufferSize[l])).ToArray()).ToArray();
        }catch{loadedLodVertexData=[];}
    }
    void EnsureGpuDraw(){if(!gpuDrawRegistered){pi.UiBuilder.Draw+=GpuFrame;gpuDrawRegistered=true;}}
    // While a buffer is swapped, Dalamud must keep calling Draw (it is where the
    // upload happens) even when GPose or the user hides the UI.
    void ForceUiDraw(bool force){
        pi.UiBuilder.DisableGposeUiHide=force||config.ShowDuringGpose;
        pi.UiBuilder.DisableUserUiHide=force;
        pi.UiBuilder.DisableCutsceneUiHide=force;
    }
    bool HiddenByGame=>gpuSwap!=null&&((client.IsGPosing&&!config.ShowDuringGpose)||gameGui.GameUiHidden);
    void GpuRestore(string reason){
        lock(gpuLock){
            if(gpuSwap is not {} swap)return;
            bool ok;
            try{ok=swap.Restore();}catch(Exception ex){ok=false;reason+=" | "+ex.GetBaseException().Message;}
            gpuSwap=null;gpuPending=null;gpuFollow=false;gpuPulse=false;gpuMesh=null;
            gpuStatus=(ok?T("已還原遊戲原本的頂點緩衝：","Restored the game's own vertex buffer: "):T("模型已被遊戲重新載入，只釋放了外掛的複本：","The game reloaded the model; only the plugin's copy was released: "))+reason;
        }
        ForceUiDraw(false);
    }
    // Update thread: undo the swap whenever the situation it was made for ends.
    void GpuWatch(){
        if(gpuSwap==null)return;
        if(!open)GpuRestore(T("視窗已關閉","window closed"));
        else if(client.IsGPosing!=gpuStartedInGpose)GpuRestore(T("進出 GPose","GPose entered/left"));
        else if(client.TerritoryType!=gpuZone)GpuRestore(T("換地圖","zone changed"));
    }
    // Present thread (UiBuilder.Draw, after the window): upload the newest shape.
    void GpuFrame(){
        lock(gpuLock){
            if(gpuSwap is not {} swap)return;
            try{
                if(!swap.StillOurs()){GpuRestore(T("遊戲已換掉或釋放這個模型","the game replaced or released the model"));return;}
                byte[]? data=null;
                if(gpuPulse&&!gpuFollow&&gpuMesh is {} mesh){
                    float wave=.5f+.5f*MathF.Sin((float)clock.Elapsed.TotalSeconds*MathF.Tau*.8f);
                    data=FlareBytes(swap,mesh,gpuFlare*wave);
                }else data=Interlocked.Exchange(ref gpuPending,null);
                if(data!=null)swap.Upload(data);
            }catch(Exception ex){GpuRestore(T("上傳失敗：","upload failed: ")+ex.GetBaseException().Message);}
        }
    }
    static byte[] FlareBytes(GpuVertexSwap swap,LiftMesh mesh,float amount){
        var bytes=(byte[])swap.Baseline.Clone();
        var mask=mesh.VertexMask();
        var moved=GpuVertexPatch.Flare(mesh.Points,mask,amount);
        GpuVertexPatch.WritePositions(bytes,mesh.VertexOffset,mesh.Stride,mesh.PositionOffset,mesh.Type,moved,mask);
        return bytes;
    }
    void GpuFollowOff(){
        if(!gpuFollow)return;
        gpuFollow=false;gpuFollowStatus="";
        if(gpuSwap is {} swap)Volatile.Write(ref gpuPending,swap.Baseline);
    }
    // Called with every skirt publish (window or background tick).
    void PublishGpuVertices(LiftMesh mesh,GarmentXpbd solver,bool fresh){
        if(!gpuFollow||gpuSwap is not {} swap)return;
        if(!ReferenceEquals(mesh,garmentSource)||mesh.Lod!=swap.Lod){gpuFollowStatus=T("物理的 Mesh／LOD 與替換的緩衝不同","Physics mesh/LOD differs from the swapped buffer");return;}
        if(!garmentRun){Volatile.Write(ref gpuPending,swap.Baseline);gpuFollowStatus=T("物理已暫停：顯示原本形狀","Physics paused: original shape");return;}
        if(!fresh||garmentAppliedPose is not {} pose||pose.Render.Length!=mesh.Points.Length)return;   // keep the last shape
        try{
            var delta=new Vector3[mesh.Points.Length];var moved=new bool[delta.Length];
            for(int i=0;i<delta.Length;i++){
                if(solver.IsPinned(i))continue;
                delta[i]=Vector3.Transform(solver.LocalVertex(i)-pose.Render[i],pose.Pelvis);moved[i]=true;
            }
            var offsets=GarmentSkinning.BindOffsets(delta,mesh.SkinWeights,mesh.SkinPalette,garmentBoneProbe.SkinReference,garmentBoneProbe.SkinCurrent);
            var bind=new Vector3[delta.Length];float worst=0;
            for(int i=0;i<bind.Length;i++){bind[i]=mesh.Points[i]+offsets[i];worst=Math.Max(worst,offsets[i].Length());}
            var bytes=(byte[])swap.Baseline.Clone();
            int n=GpuVertexPatch.WritePositions(bytes,mesh.VertexOffset,mesh.Stride,mesh.PositionOffset,mesh.Type,bind,moved);
            Volatile.Write(ref gpuPending,bytes);gpuFollowFrames++;
            gpuFollowStatus=T($"跟隨物理：{n} 個頂點｜最大位移 {worst*100:F1} cm｜已更新 {gpuFollowFrames} 次",$"Following physics: {n} vertices | max offset {worst*100:F1} cm | {gpuFollowFrames} updates");
        }catch(Exception ex){gpuFollowStatus=T("這一幀略過：","Frame skipped: ")+ex.GetBaseException().Message;}
    }
    void DrawGpuVertexControls(LiftMesh mesh){
        if(!ImGui.CollapsingHeader(T("P3：直接改寫實際裙子的頂點（實驗，0.5.46）","P3: rewrite the real skirt's vertices (experimental, 0.5.46)")))return;
        EnsureGpuDraw();
        ImGui.TextWrapped(T("不再透過 12 根裙骨，而是把物理結果直接寫進遊戲的頂點緩衝，讓實際裙子照綠線變形。遊戲原本的緩衝不能改，所以先換成一份可寫的複本；隨時可以還原。",
            "Instead of the 12 skirt bones, the physics result is written straight into the game's vertex buffer so the real skirt follows the green wireframe. The game's buffer is read-only, so it is swapped for a writable copy; restore at any time."));
        ImGui.TextWrapped(T("注意：穿同一件衣服的其他角色也會一起變；光影（法線）不會重算；換裝、進出 GPose、換地圖或關閉視窗會自動還原。第一次測試前建議先存好 Brio 場景。",
            "Note: other actors wearing the same item change too; normals are not recomputed; outfit change, entering/leaving GPose, zone change or closing the window restores automatically. Save your Brio scene before the first test."));
        uint size=mesh.Lod<loadedVertexBufferSizes.Length?loadedVertexBufferSizes[mesh.Lod]:0;
        byte[]? mdl=mesh.Lod<loadedLodVertexData.Length?loadedLodVertexData[mesh.Lod]:null;
        nint? actor=GarmentSourceAddress();
        if(gpuSwap==null){
            if(ImGui.Button(T("步驟 2：讀回比對（只讀）","Step 2: read back and compare (read-only)"))){
                try{gpuVerifyStatus=actor is {} a&&mdl!=null&&size>0?GpuVertexSwap.Verify(a,meshSlot,mesh.Lod,size,mdl):"No actor or MDL data";}
                catch(Exception ex){gpuVerifyStatus="Read back failed: "+ex.GetBaseException().Message;}
            }
            if(gpuVerifyStatus.Length>0)ImGui.TextWrapped(gpuVerifyStatus);
            ImGui.SliderFloat(T("測試外推量 (m)","Test flare (m)"),ref gpuFlare,-.05f,.20f,"%.2f");
            if(ImGui.Button(T("步驟 3：換成可寫緩衝並把裙擺外推","Step 3: swap in a writable buffer and flare the hem"))){
                try{
                    if(actor is not {} a||mdl==null||size==0)throw new InvalidOperationException("No actor or MDL data");
                    if(mesh.SelectedFaceCount==0)throw new InvalidOperationException(T("先選取布料","Select the cloth first"));
                    lock(gpuLock){
                        gpuSwap=GpuVertexSwap.Create(a,meshSlot,mesh.Lod,size,mdl);
                        gpuMesh=mesh;gpuStartedInGpose=client.IsGPosing;gpuZone=client.TerritoryType;gpuFollowFrames=0;
                        gpuPending=FlareBytes(gpuSwap,mesh,gpuFlare);
                    }
                    ForceUiDraw(true);
                    gpuStatus=T($"已替換 LOD{mesh.Lod} 頂點緩衝（{gpuSwap.ByteWidth} bytes，{gpuSwap.Slots.Length} 個指標）。看實際裙子有沒有外擴。",
                        $"Swapped the LOD{mesh.Lod} vertex buffer ({gpuSwap.ByteWidth} bytes, {gpuSwap.Slots.Length} pointer slot). Check whether the real skirt flares out.");
                }catch(Exception ex){gpuStatus=T("替換失敗：","Swap failed: ")+ex.GetBaseException().Message;}
            }
        }else{
            var swap=gpuSwap;
            ImGui.TextWrapped(T($"已替換 LOD{swap.Lod}｜已上傳 {swap.Uploads} 次",$"Swapped LOD{swap.Lod} | {swap.Uploads} uploads"));
            if(!gpuFollow){
                if(ImGui.SliderFloat(T("測試外推量 (m)","Test flare (m)"),ref gpuFlare,-.05f,.20f,"%.2f")&&gpuMesh is {} m)Volatile.Write(ref gpuPending,FlareBytes(swap,m,gpuFlare));
                ImGui.Checkbox(T("每幀脈動（測試每幀更新）","Pulse every frame (tests per-frame updates)"),ref gpuPulse);
            }
            bool follow=gpuFollow;
            if(ImGui.Checkbox(T("步驟 4：實際裙子跟隨物理（取代 Brio 裙骨寫回）","Step 4: real skirt follows the physics (replaces Brio skirt bones)"),ref follow)){
                if(follow){
                    if(!ReferenceEquals(mesh,garmentSource)||mesh.Lod!=swap.Lod)gpuFollowStatus=T("請先用這個 Mesh 啟動物理","Start the physics on this mesh first");
                    else{StopSkirtWrite();skirtWriteStatus="";gpuPulse=false;gpuFollow=true;gpuFollowFrames=0;gpuFollowStatus=T("等待物理更新…","Waiting for a physics step…");}
                }else GpuFollowOff();
            }
            if(gpuFollow&&gpuFollowStatus.Length>0)ImGui.TextWrapped(gpuFollowStatus);
            if(gpuFollow)ImGui.TextWrapped(T("需要「推薦物理設定」（蒙皮動態固定點＋姿勢同步）。Brio 裙骨寫回會自動關閉，兩者不能同時開。",
                "Needs the recommended physics (skinned pins + pose sync). Brio skirt-bone writeback is turned off; the two cannot run together."));
            if(ImGui.Button(T("還原遊戲原本的緩衝","Restore the game's buffer")))GpuRestore(T("手動","manual"));
        }
        if(gpuStatus.Length>0)ImGui.TextWrapped(gpuStatus);
        if(ImGui.CollapsingHeader(T("步驟 1：GPU 緩衝探測（唯讀）","Step 1: GPU buffer probe (read-only)")))DrawVertexBufferProbe();
    }
    void DrawVertexBufferProbe(){
        if(ImGui.Button(T("探測目前部位的 GPU 緩衝","Probe GPU buffers of the current slot"))){
            try{
                vertexProbeReport=GarmentSourceAddress() is {} address?SkeletonProbe.ProbeVertexBuffers(address,meshSlot,loadedVertexBufferSizes,loadedIndexBufferSizes):["No actor"];
            }catch(Exception ex){vertexProbeReport=["Probe failed: "+ex.GetBaseException().Message];}
        }
        if(vertexProbeReport.Count>0){
            ImGui.SameLine();
            if(ImGui.Button(T("複製結果","Copy result")))ImGui.SetClipboardText(string.Join("\n",vertexProbeReport));
            foreach(var line in vertexProbeReport.Take(80))ImGui.TextWrapped(line);
        }
    }
    uint[] loadedVertexBufferSizes=[],loadedIndexBufferSizes=[];
    List<string> vertexProbeReport=[];
}
