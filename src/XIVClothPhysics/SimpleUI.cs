using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;

// 0.5.68: UI clean-up. The everyday screen keeps only what a user adjusts;
// every fix from 0.5.42-0.5.67 stays available (and defaults on) under the
// advanced settings, with short names and the explanation as a tooltip.
// No physics behaviour changes here.
public sealed partial class Plugin {
    void Tip(string zh,string en){if(ImGui.IsItemHovered())ImGui.SetTooltip(T(zh,en));}
    bool Toggle(string zh,string en,ref bool value,string tipZh,string tipEn){bool changed=ImGui.Checkbox(T(zh,en),ref value);Tip(tipZh,tipEn);return changed;}

    // Everything that proved itself in 0.5.51-0.5.67, as tested together.
    void ApplyCollisionFixDefaults(){
        bodySdfEnabled=true;bodySdfFrictionOn=true;bodySdfFriction=.6f;bodySdfKeepSides=true;bodySdfFaces=true;bodySdfKey=null;
        garmentKeepSides=true;garmentThroughLeg=true;garmentDeepTargets=true;
        bodyAutoFit=true;bodyAutoFitFor=null;garmentGround=true;bodyAutoLegsEnabled=true;bodyLegGarments=true;autoHangingParts=true;garmentSceneGravity=true;garmentLegDrapeTargets=true;garmentSmoothJumps=true;garmentJumpSeconds=.6f;garmentPelvisFit=true;garmentPelvisCap=float.NaN;bodyBand=.05f;
        racialDeform=true;racialInheritParent=true;racialRest=true;racialModelOverride=0;ResetRacialDeform();
        gpuFollowers=true;gpuFollowBuiltFor=null;gpuFacePush=true;gpuPushLatest=true;gpuPushSkinOnly=true;gpuPushBindTolerance=true;
        gpuPushMaxLift=.045f;gpuPushHold=true;gpuPushFreeFacesOnly=true;gpuPushSpread=true;gpuFaceGap=.003f;
    }

    // P3 in one switch: swap the buffer (verifying it holds the MDL data) and follow the physics.
    void GpuEnable(LiftMesh mesh){
        if(!ReferenceEquals(mesh,garmentSource))throw new InvalidOperationException(T("請先用這件衣物啟動物理","Start the physics on this garment first"));
        uint size=mesh.Lod<loadedVertexBufferSizes.Length?loadedVertexBufferSizes[mesh.Lod]:0;
        byte[]? mdl=mesh.Lod<loadedLodVertexData.Length?loadedLodVertexData[mesh.Lod]:null;
        if(GarmentSourceAddress() is not {} actor||mdl==null||size==0)throw new InvalidOperationException(T("找不到角色或模型資料","No actor or model data"));
        lock(gpuLock){
            gpuSwap=GpuVertexSwap.Create(actor,meshSlot,mesh.Lod,size,mdl);
            gpuMesh=mesh;gpuStartedInGpose=client.IsGPosing;gpuZone=client.TerritoryType;gpuFollowFrames=0;
            gpuPending=gpuSwap.Baseline;
        }
        ForceUiDraw(true);
        StopSkirtWrite();skirtWriteStatus="";gpuPulse=false;gpuFollow=true;gpuFollowBuiltFor=null;
        gpuStatus=T("實際裙子已改由物理帶動。","The real skirt now follows the physics.");
        gpuFollowStatus=T("等待物理更新…","Waiting for a physics step…");
    }

    void DrawSimpleRealSkirt(LiftMesh mesh){
        ImGui.Separator();ImGui.TextUnformatted(T("實際角色","On the character"));
        EnsureGpuDraw();
        bool on=gpuSwap!=null&&gpuFollow;
        if(Toggle("讓實際裙子跟著物理動","Make the real skirt follow the physics",ref on,
            "直接改寫遊戲裡這件衣服的頂點，畫面上的裙子會照物理（綠線）變形。穿同一件衣服的其他角色會一起變；換裝、進出 GPose、換地圖或關閉視窗時自動還原。",
            "Rewrites this garment's vertices in the game so the skirt you see follows the physics (green). Other actors wearing it change too; outfit change, GPose enter/leave, zone change or closing the window restores it.")){
            if(on){try{GpuEnable(mesh);}catch(Exception ex){gpuStatus=T("無法啟用：","Could not enable: ")+ex.GetBaseException().Message;}}
            else GpuRestore(T("手動關閉","turned off"));
        }
        if(bodySdfEnabled&&bodySdfTask!=null)ImGui.TextWrapped(bodySdfStatus);
        if(autoLegsStatus.Length>0)ImGui.TextWrapped(autoLegsStatus);
        if(gpuSwap!=null&&gpuFollow){if(gpuFollowStatus.Length>0)ImGui.TextWrapped(gpuFollowStatus);}
        else if(gpuStatus.Length>0)ImGui.TextWrapped(gpuStatus);
        if(ImGui.Button(T("複製診斷資訊","Copy diagnostics")))ImGui.SetClipboardText(GpuDiagnostics());
        Tip("回報問題時，把這份貼給開發者（含所有開關狀態與數值）。","Paste this when reporting a problem (all switches and numbers).");
    }

    void DrawCollisionFixes(){
        if(!ImGui.CollapsingHeader(T("碰撞修正（0.5.51–0.5.67，預設全開）","Collision fixes (0.5.51-0.5.67, all on by default)")))return;
        if(ImGui.Button(T("全部恢復推薦值","Restore all recommended values"))){ApplyCollisionFixDefaults();RestartGarment(true);garmentPoseInterrupted=true;}
        ImGui.TextUnformatted(T("實心皮膚","Solid skin"));
        if(Toggle("實心皮膚碰撞","Solid skin collision",ref bodySdfEnabled,
            "0.5.62：把身體皮膚當成實心，不論布料陷多深都知道往哪邊推、推多遠。建立需要幾秒。",
            "0.5.62: the skin is solid, so cloth at any depth knows which way and how far to go. Takes a few seconds to build."))bodySdfKey=null;
        if(bodySdfEnabled){
            ImGui.TextWrapped(BodySdfLiveStatus());
            Toggle("皮膚摩擦","Skin friction",ref bodySdfFrictionOn,
                "0.5.63：貼在腿上的布料跟著那段腿一起動，不會從抬起的大腿上滑下去。",
                "0.5.63: cloth resting on a leg moves with it instead of sliding off a rising thigh.");
            if(bodySdfFrictionOn){ImGui.SliderFloat(T("摩擦力","Friction"),ref bodySdfFriction,0,1,"%.2f");Tip("1＝完全黏住","1 = sticks");}
            Toggle("記住布料在哪一側","Keep the cloth's side",ref bodySdfKeepSides,
                "0.5.64：快速移動時布料一下子越過大腿中線，也會從原本那一側推出。",
                "0.5.64: cloth carried past a thigh's middle by a fast move is still pushed out on its own side.");
            Toggle("也檢查三角面","Check faces too",ref bodySdfFaces,
                "0.5.65–0.5.66：大腿從大三角形中間穿出來時也推開；貼著腿的正常弧度不推。",
                "0.5.65-0.5.66: pushes a big triangle off a thigh poking through its middle; the normal curve of a face hugging the leg is left alone.");
        }
        ImGui.TextUnformatted(T("腿與導引","Legs and guide"));
        Toggle("膠囊版：記住在腿的哪一側","Capsule version: keep the side of each leg",ref garmentKeepSides,
            "0.5.58–0.5.59：實心皮膚的後備。",
            "0.5.58-0.5.59: backup for the solid skin.");
        if(garmentKeepSides)ImGui.TextWrapped(T($"已放回原側：{garmentSideFlips} 次",$"Put back on its side: {garmentSideFlips} times"));
        Toggle("不把布料拉穿腿","Do not pull cloth through a leg",ref garmentThroughLeg,
            "0.5.59–0.5.60：腿張得很開時，骨骼帶出的裙子在大腿後面；不再沿直線把布料拉過去（含「卡進身體自動拉回」）。",
            "0.5.59-0.5.60: with legs wide, the bone-driven skirt sits behind the thigh; the cloth is no longer pulled straight through (including untrap).");
        if(garmentThroughLeg)ImGui.TextWrapped(T($"目前被擋下的目標：約 {garmentThroughLegCount:F0} 個",$"Targets held back now: about {garmentThroughLegCount:F0}"));
        Toggle("偵測更深的下沉目標","Notice deeper sunk targets",ref garmentDeepTargets,
            "0.5.57：大腿較粗時，深陷腿內的骨骼目標也能察覺，不再把布料拉進腿裡。",
            "0.5.57: with thick thighs, targets deep inside the leg are noticed and no longer pull the cloth in.");
        Toggle("姿勢突然改變時平滑過渡","Smooth transition when the pose changes at once",ref garmentSmoothJumps,
            "0.5.70：Brio 直接套用姿勢時，身體在設定的時間內從舊姿勢動到新姿勢，讓腿把布料推開或撐起，而不是直接從穿模的形狀開始。",
            "0.5.70: when Brio applies a pose at once, the body moves from the old pose to the new one over the set time, so the legs push or lift the cloth instead of starting from a clipped shape.");
        if(garmentSmoothJumps){
            ImGui.SliderFloat(T("過渡時間 (秒)","Transition time (s)"),ref garmentJumpSeconds,.2f,2,"%.1f");
            Tip("越長越不容易穿模，但套用姿勢後要等越久才定型。","Longer is safer but the cloth takes longer to settle after a pose change.");
            ImGui.TextWrapped(T($"已平滑過渡：{garmentJumpCount} 次（上次跳變 {garmentLastJump*100:F0} cm）{(garmentTimeline.InTransition?"｜過渡中":"")}",$"Smoothed: {garmentJumpCount} times (last jump {garmentLastJump*100:F0} cm){(garmentTimeline.InTransition?" | in transition":"")}"));
        }
        if(Toggle("自動加入身上的下身與鞋子做腿部碰撞","Add the worn legs and feet models to the leg collision",ref bodyAutoLegsEnabled,
            "0.5.71／0.5.74：上衣模型裡沒有大腿；啟動物理時自動讀取角色身上穿的下身（裙子本身除外）與鞋子模型，把皮膚加入身體碰撞。",
            "0.5.71/0.5.74: a top model has no thighs; when the physics starts, the legs (unless it is the skirt itself) and feet models the actor wears are read and their skin added to the body collision."))RequestAutoLegs();
        if(Toggle("絲襪、褲襪、靴子也算腿部碰撞","Stockings, tights and boots count as legs",ref bodyLegGarments,
            "0.5.74：下身與鞋子模型裡主要綁在腿部骨骼的部分（過膝襪、吊帶襪、褲襪、長靴）也加入碰撞，不只皮膚。",
            "0.5.74: the parts of the legs and feet models moved mainly by the leg bones (over-knee socks, garter stockings, tights, boots) join the collision, not only skin."))RequestAutoLegs();
        if(Toggle("上衣沒有裙骨的長下擺也模擬","Tops: simulate long hems without skirt bones",ref autoHangingParts,
            "0.5.73：衣擺、燕尾等只綁在腰部骨骼、垂到腰下很遠的部分，原本遊戲會整片跟著骨盆硬轉，坐下或跨步時會穿進腿裡。開啟後這些部分也交給物理（上端固定），重新載入衣物後生效。",
            "0.5.73: coat tails and hems bound only to the pelvis, hanging well below the waist, are moved rigidly by the game and cut into the legs when sitting or striding. When on they are simulated too (top edge pinned); applies when the garment is reloaded."))AutoSegmentLoaded();
        if(Toggle("腿部帶動的外套下擺改跟骨盆","Leg-driven coat hems follow the pelvis",ref garmentLegDrapeTargets,
            "0.5.76：外套一圈或前片若被遊戲綁在大腿上，張腿時會被拉成一片平板。開啟後這些部分的跟隨目標改成跟著骨盆的原本形狀，由重力和腿部碰撞決定垂墜。",
            "0.5.76: a coat ring or front panel the game binds to the thighs is stretched into a flat sheet when the legs spread. When on, these parts follow the pelvis-carried original shape; gravity and leg collision shape the drape."))ResetPoseSync();
        Toggle("重力方向跟著 Brio 模型旋轉","Gravity follows a Brio model rotation",ref garmentSceneGravity,
            "0.5.75：用 Brio 的模型變形（Model Transform）把整個角色轉倒時，布料原本仍往角色的腳的方向掉。開啟後重力與地面改用真正的下方。",
            "0.5.75: when Brio's Model Transform tilts the whole actor, the cloth used to fall toward the actor's feet. When on, gravity and the floor use the real down.");
        if(garmentGravityStatus.Length>0)ImGui.TextWrapped(garmentGravityStatus);
        Toggle("地面碰撞","Ground collision",ref garmentGround,
            "0.5.69：以角色站立點的高度當地面，躺下或跪坐時長裙不會穿過地板。",
            "0.5.69: the actor's root height is the floor, so a long skirt does not fall through it when lying or kneeling.");
        ImGui.TextUnformatted(T("膠囊","Capsules"));
        if(Toggle("依實際體表自動擬合膠囊","Fit capsules to the actual skin",ref bodyAutoFit,
            "0.5.57：大腿較粗的 Bibo+ 需要。",
            "0.5.57: needed for thicker Bibo+ thighs."))bodyAutoFitFor=null;
        if(bodyAutoFit&&bodyFitStatus.Length>0)ImGui.TextWrapped(bodyFitStatus);
        if(Toggle("腰部膠囊不超過裙子腰圍","Keep the pelvis capsule inside the skirt waist",ref garmentPelvisFit,
            "0.5.51：原版裙子沒有臀部皮膚時特別需要，避免裙子被撐大。",
            "0.5.51: needed when there is no hip skin (vanilla skirts), so the skirt is not inflated."))garmentPelvisCap=float.NaN;
        if(garmentPelvisFitStatus.Length>0)ImGui.TextWrapped(garmentPelvisFitStatus);
    }
}
