using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using System.Numerics;
namespace XIVClothPhysics;

public sealed partial class Plugin {
    readonly record struct GarmentActorSample(GarmentActorKey Key,string Name,Vector3 Position,float Rotation);
    GarmentActorKey? garmentGposeSelected;
    bool garmentWasGpose;
    string garmentActorStatus="LocalPlayer";
    GarmentActorKey? garmentRootActor;
    static GarmentActorSample? CopyGarmentActor(IGameObject? actor){
        if(actor is not ICharacter||actor.Address==0)return null;
        // Copy scalar values now; object table wrappers are not cached by us.
        var key=new GarmentActorKey(actor.ObjectIndex,actor.GameObjectId,actor.Address);
        var pos=actor.Position;var rot=actor.Rotation;
        if(!key.Valid||!float.IsFinite(pos.LengthSquared())||!float.IsFinite(rot))return null;
        return new(key,actor.Name.ToString(),pos,rot);
    }
    GarmentActorSample? ReadGarmentActor(int index){
        if(index<0||index>=objects.Length)return null;
        var sample=CopyGarmentActor(objects[index]);
        return sample is GarmentActorSample a&&a.Key.Index==index?a:null;
    }
    void SyncGarmentActorMode(){
        bool gp=client.IsGPosing;
        if(gp==garmentWasGpose)return;
        garmentWasGpose=gp;garmentGposeSelected=null;garmentRootActor=null;
        RestartGarment();
        garmentActorStatus=gp?"GPose: select an actor":"LocalPlayer";
    }
    GarmentActorSample? ResolveGarmentActor(){
        if(!client.IsLoggedIn)return null;
        if(!client.IsGPosing){
            var local=CopyGarmentActor(objects.LocalPlayer);
            garmentActorStatus=local is GarmentActorSample l?$"LocalPlayer | slot {l.Key.Index}":"LocalPlayer unavailable";
            return local;
        }
        if(garmentGposeSelected is not GarmentActorKey selected){
            garmentActorStatus="GPose: select a character explicitly";return null;
        }
        var current=ReadGarmentActor(selected.Index);
        if(GarmentActorSelection.Resolve(true,null,selected,current?.Key)==null){
            garmentGposeSelected=null;garmentRootActor=null;
            RestartGarment();
            garmentActorStatus="GPose: selected actor removed or replaced; select again";
            return null;
        }
        garmentActorStatus=$"GPose actor | slot {selected.Index} | {current!.Value.Name}";
        return current;
    }
    void DrawGarmentActorSelection(){
        SyncGarmentActorMode();
        ImGui.TextWrapped(T("物理角色來源（根節點與碰撞共用）","Physics actor source (shared root and collision)"));
        if(!client.IsGPosing){
            ImGui.TextWrapped(T("普通模式：本地角色。進入 GPose 後請手動選擇角色。","Normal mode: LocalPlayer. Select a character explicitly after entering GPose."));
            return;
        }
        string label=garmentGposeSelected is GarmentActorKey k?$"GPose slot {k.Index}":T("請選擇 GPose 角色","Select GPose actor");
        if(ImGui.BeginCombo("##GarmentGposeActor",label)){
            try{
                int count=0;
                for(int i=GarmentActorSelection.FirstGpose;i<=Math.Min(GarmentActorSelection.LastGpose,objects.Length-1);i++){
                    if(ReadGarmentActor(i) is not GarmentActorSample a)continue;
                    count++;
                    bool active=garmentGposeSelected is GarmentActorKey s&&GarmentActorSelection.Matches(s,a.Key);
                    if(ImGui.Selectable($"[{i}] {a.Name}##GarmentActor{i}",active)&&!active){
                        garmentGposeSelected=a.Key;garmentRootActor=null;RestartGarment();
                        garmentActorStatus=$"GPose actor | slot {i} | {a.Name}";
                    }
                }
                if(count==0)ImGui.TextUnformatted(T("未找到 GPose 角色候選","No GPose character candidates"));
            }finally{ImGui.EndCombo();}
        }
        ImGui.TextWrapped(T("請先讓選定角色站立，再校準骨盆。這裡不會自動選擇 Brio 的角色，也不會退回 LocalPlayer。","Stand the selected character upright before pelvis calibration. No automatic Brio selection or LocalPlayer fallback."));
        ImGui.TextWrapped(garmentActorStatus);
    }
}
