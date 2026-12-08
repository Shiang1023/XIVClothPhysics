using Dalamud.Bindings.ImGui;
using System.Numerics;
namespace XIVClothPhysics;

// 0.5.26 stability fixes. Each one has a switch so it can be compared with
// the 0.5.25 behaviour in the same pose without rebuilding.
public sealed partial class Plugin {
    bool garmentWritebackCompensate=true,garmentHoldPose=true,garmentSoftLimits=true,garmentDepenetrationCap=true;
    float garmentDepenetrationSpeed=.3f;
    int garmentHeldSamples,writebackCompensatedBones;
    Dictionary<string,Vector3> sampledWriteback=new();
    Dictionary<string,Quaternion> sampledWritebackTurn=new();

    // Brio applies the skirt-bone offsets during the skeleton update, before
    // the pose is sampled here. Remember what was applied for this sample so
    // it can be removed from the animation target (otherwise the writeback
    // feeds back into its own input and settles at about half the physics).
    void CaptureAppliedWriteback(){
        sampledWriteback=garmentWritebackCompensate&&skirtLayer is {} layer?layer.AppliedSnapshot():new();
        sampledWritebackTurn=garmentWritebackCompensate&&skirtLayer is {} turnLayer?turnLayer.AppliedRotationSnapshot():new();
    }
    GarmentSkinning.BonePose[] SkinCurrentForTargets(){
        var current=garmentBoneProbe.SkinCurrent;
        writebackCompensatedBones=0;
        if(!garmentWritebackCompensate||sampledWriteback.Count==0&&sampledWritebackTurn.Count==0)return current;
        var copy=(GarmentSkinning.BonePose[])current.Clone();
        for(int i=0;i<copy.Length;i++)
            {
                bool hit=false;
                if(sampledWriteback.TryGetValue(copy[i].Name,out var applied)){copy[i]=copy[i] with{Position=copy[i].Position-applied};hit=true;}
                // Applied turn D: sampled = D * animated, so animated = conj(D) * sampled.
                if(sampledWritebackTurn.TryGetValue(copy[i].Name,out var turn)){copy[i]=copy[i] with{Rotation=Quaternion.Normalize(Quaternion.Conjugate(turn)*copy[i].Rotation)};hit=true;}
                if(hit)writebackCompensatedBones++;
            }
        return copy;
    }
    bool CanHoldPose(double now)=>garmentHoldPose&&garmentSyncPose&&garmentLastValidPose>=0&&now-garmentLastValidPose<=.25&&garmentTimeline.Count>0;

    void DrawStabilityControls(GarmentXpbd g){
        if(skirtLayer!=null)skirtLayer.FadeOnInvalid=garmentHoldPose;
        if(!ImGui.CollapsingHeader(T("穩定性修正（0.5.26，可逐項關閉比較）","Stability fixes (0.5.26, toggle to compare)")))return;
        if(ImGui.Checkbox(T("1. 扣除已寫回的裙骨位移（防止寫回回授）","1. Remove applied skirt-bone offsets from the target (writeback feedback)"),ref garmentWritebackCompensate)){sampledWriteback=new();ResetPoseSync();}
        ImGui.TextWrapped(T("關閉＝0.5.25 行為：動畫目標包含上一幀寫回的位移。","Off = 0.5.25: the animation target includes last frame's writeback."));
        ImGui.Checkbox(T("2. 取樣短暫失敗時沿用上一個姿勢（0.25 秒內）","2. Hold the last pose through brief sample failures (0.25 s)"),ref garmentHoldPose);
        ImGui.Checkbox(T("3. 大幅換姿勢時布料跟著移動，超出安全範圍時就地恢復而非停止","3. Follow large pose jumps; recover in place instead of stopping"),ref garmentSoftLimits);
        ImGui.Checkbox(T("4. 限制碰撞推開造成的往外速度","4. Cap outward speed from collision push-out"),ref garmentDepenetrationCap);
        if(garmentDepenetrationCap){
            ImGui.SliderFloat(T("推開後最大往外速度 (m/s)","Max push-out speed (m/s)"),ref garmentDepenetrationSpeed,0,2,"%.2f");
            garmentDepenetrationSpeed=Math.Clamp(garmentDepenetrationSpeed,0,2);
        }
        ImGui.TextWrapped($"Writeback compensated bones {writebackCompensatedBones} | held samples {garmentHeldSamples} | target jumps {g.TargetJumps} (last {g.LastTargetJump*1000:F0} mm) | in-place recoveries {g.SoftRecoveries}");
    }
}
