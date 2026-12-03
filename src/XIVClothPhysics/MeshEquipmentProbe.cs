using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
namespace XIVClothPhysics;
internal sealed unsafe partial class SkeletonProbe {
    internal static string? VanillaEquipmentPath(nint player,int slot,out string status){
        status="Equipment snapshot unavailable";
        if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16"){status="Unsupported Dalamud assembly; enter MDL path manually";return null;}
        if(slot<0||slot>4||!Read<GameObject>(player,out var obj)||obj.DrawObject==null||
           !Read<CharacterBase>((nint)obj.DrawObject,out var ch)||ch.Skeleton==null||ch.SlotCount<5||
           !Read<Human>((nint)obj.DrawObject,out var h)||h.SlotNeedsUpdateBitfield!=0)return null;
        var id=slot switch{0=>h.Head.Id,1=>h.Top.Id,2=>h.Arms.Id,3=>h.Legs.Id,_=>h.Feet.Id};
        if(id==0||h.RaceSexId<101||h.RaceSexId>2001){status="Empty slot or invalid race";return null;}
        if(!Read<GameObject>(player,out var again)||again.DrawObject!=obj.DrawObject||
           !Read<Human>((nint)obj.DrawObject,out var h2)||h2.SlotNeedsUpdateBitfield!=0||h2.RaceSexId!=h.RaceSexId||
           id!=(slot switch{0=>h2.Head.Id,1=>h2.Top.Id,2=>h2.Arms.Id,3=>h2.Legs.Id,_=>h2.Feet.Id}))return null;
        string suffix=new[]{"met","top","glv","dwn","sho"}[slot];
        status="Vanilla candidate (not resolved render resource; race fallback may be required)";
        return $"chara/equipment/e{id:D4}/model/c{h.RaceSexId:D4}e{id:D4}_{suffix}.mdl";
    }
}
