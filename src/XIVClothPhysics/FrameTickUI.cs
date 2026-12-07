using Dalamud.Bindings.ImGui;
namespace XIVClothPhysics;

// 0.5.32: run the garment even when the window is collapsed or GPose hides
// the UI, read equipment from the selected actor, and notice outfit changes.
public sealed partial class Plugin {
    long frameIndex,lastDrawFrame=-10;
    bool garmentFastSelf=true,garmentWatchEquipment=true;
    string garmentEquipPath="",garmentEquipStatus="";
    double nextEquipCheck;
    nint garmentEquipActor;

    // The window draws after Update in the same frame. If it did not draw
    // last frame (collapsed, hidden by GPose), step and publish from here.
    void HeadlessGarmentTick(){
        if(lastDrawFrame>=frameIndex-1||garment is not {} g||garmentSource is not {} mesh)return;
        try{
            StepGarment();
            PublishSkirtWrite(mesh,g,WritebackReady(mesh,g));
        }catch(Exception ex){garmentRun=false;garmentStatus="Paused (background): "+ex.GetBaseException().Message;}
    }
    // Selected GPose/Brio actor if any, else the local player.
    nint? GarmentSourceAddress(){
        if(ResolveGarmentActor() is {} actor&&actor.Key.Address!=0)return actor.Key.Address;
        return objects.LocalPlayer is {} p?p.Address:null;
    }
    void RememberEquipment(){
        garmentEquipStatus="";garmentEquipPath="";garmentEquipActor=0;nextEquipCheck=0;
        if(ResolveGarmentActor() is not {} actor)return;
        garmentEquipActor=actor.Key.Address;
        garmentEquipPath=SkeletonProbe.VanillaEquipmentPath(actor.Key.Address,meshSlot,out _)??"";
    }
    // About once a second: the simulated actor must still wear the same
    // equipment model in the loaded slot; otherwise pause instead of
    // simulating a garment that is no longer on screen.
    void CheckEquipmentChange(double now){
        if(!garmentWatchEquipment||!garmentRun||garmentEquipPath.Length==0||now<nextEquipCheck)return;
        nextEquipCheck=now+1;
        if(ResolveGarmentActor() is not {} actor)return;
        if(actor.Key.Address!=garmentEquipActor){garmentEquipStatus="";return;}
        var path=SkeletonProbe.VanillaEquipmentPath(actor.Key.Address,meshSlot,out _);
        if(path==null||path==garmentEquipPath)return;
        garmentRun=false;StopSkirtWrite();
        garmentEquipStatus=T($"偵測到裝備變更（{garmentEquipPath} → {path}），已暫停。請重新讀取衣物模型。",$"Equipment changed ({garmentEquipPath} -> {path}); paused. Load the garment model again.");
        garmentStatus=garmentEquipStatus;
    }
    void DrawFrameTickControls(GarmentXpbd g){
        if(!ImGui.CollapsingHeader(T("效能與執行（0.5.32）","Performance and runtime (0.5.32)")))return;
        if(ImGui.Checkbox(T("13. 自碰撞每步只找一次鄰近點（較快）","13. Gather self-contact pairs once per step (faster)"),ref garmentFastSelf))RebaseGarmentExperiment();
        ImGui.Checkbox(T("14. 偵測裝備變更並自動暫停","14. Pause when the actor's equipment changes"),ref garmentWatchEquipment);
        ImGui.TextWrapped(T("視窗收合或 GPose 隱藏介面時，物理與 Brio 寫回會在背景繼續執行。","Physics and Brio writeback keep running when the window is collapsed or GPose hides the UI."));
        ImGui.TextWrapped($"Self pairs {g.SelfPairs} | self contacts {g.SelfContacts} | background {(lastDrawFrame<frameIndex-1?"yes":"no")}{(garmentEquipStatus.Length>0?" | "+garmentEquipStatus:"")}");
    }
}
