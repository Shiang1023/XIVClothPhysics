using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
namespace XIVClothPhysics;

internal sealed unsafe partial class SkeletonProbe {
    // 0.6.0: every model the actor's human draw object renders (equipment,
    // accessories, hair, face, tail/ears; weapons are separate draw objects),
    // with the attribute and shape masks the game applies right now.
    internal sealed record ExportModelSample(int Slot,string Name,uint AttributeMask,uint ShapeMask,string[] Materials);
    internal static ExportModelSample[]? SampleExportModels(nint player,out string status){
        status="Unavailable";
        try{
            if(!Read<GameObject>(player,out var obj)||obj.DrawObject==null){status="No draw object";return null;}
            nint draw=(nint)obj.DrawObject;
            if(!Read<Human>(draw,out var human)||human.RaceSexId<101||human.RaceSexId>2001||human.SlotNeedsUpdateBitfield!=0||
               !Read<CharacterBase>(draw,out var ch)||ch.Skeleton==null||ch.SlotCount<1||ch.SlotCount>32||
               !ArrayRead<nint>((nint)ch.Models,ch.SlotCount,out var slots)){status="Equipment is changing or model slots unavailable";return null;}
            var result=new List<ExportModelSample>();
            for(int slot=0;slot<slots.Length;slot++){
                if(slots[slot]==0)continue;
                if(!Read<Model>(slots[slot],out var m)||m.Skeleton!=ch.Skeleton||m.ModelResourceHandle==null||
                   m.MaterialCount<0||m.MaterialCount>128)continue;
                nint resource=(nint)m.ModelResourceHandle;
                if(!Read<ResourceHandle>(resource,out var rh)||rh.RefCount==0||!ReadResourceName(resource,rh,out var name))continue;
                var materials=SampleMaterials(m).Select(x=>x.Name).ToArray();
                result.Add(new(slot,name,m.EnabledAttributeIndexMask,m.EnabledShapeKeyIndexMask,materials));
            }
            if(!Read<GameObject>(player,out var again)||again.DrawObject!=obj.DrawObject||
               !Read<CharacterBase>(draw,out var ch2)||ch2.Models!=ch.Models||ch2.SlotCount!=ch.SlotCount||
               !ArrayRead<nint>((nint)ch2.Models,ch2.SlotCount,out var slots2)||!slots.SequenceEqual(slots2)){status="Models changed during the snapshot; retry";return null;}
            status=$"{result.Count} models";
            return result.ToArray();
        }catch(Exception ex){status="Model snapshot failed: "+ex.GetType().Name;return null;}
    }
}
