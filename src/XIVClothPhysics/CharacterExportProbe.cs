using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using System.Numerics;
namespace XIVClothPhysics;

internal sealed unsafe partial class SkeletonProbe {
    // 0.6.0: every model the actor's human draw object renders (equipment,
    // accessories, hair, face, tail/ears; weapons are separate draw objects),
    // with the attribute and shape masks the game applies right now.
    internal sealed record ExportModelSample(int Slot,string Name,uint AttributeMask,uint ShapeMask,string[] Materials);
    // 0.6.1: the character's colours as the shaders receive them (linear):
    // 0 skin (w = muscle), 1 skin fresnel, 2 lips (w = opacity), 3 hair,
    // 4 hair fresnel, 5 hair highlight, 6 left eye, 7 right eye, 8 option (limbal/tattoo).
    internal static Vector4[]? SampleCustomizeColors(nint player){
        try{
            if(!Read<GameObject>(player,out var obj)||obj.DrawObject==null)return null;
            if(!Read<Human>((nint)obj.DrawObject,out var human)||human.CustomizeParameterCBuffer==null)return null;
            if(!Read<ConstantBuffer>((nint)human.CustomizeParameterCBuffer,out var cb)||cb.UnsafeSourcePointer==null)return null;
            if(!ArrayRead<Vector4>((nint)cb.UnsafeSourcePointer,9,out var colors))return null;
            return colors.All(c=>float.IsFinite(c.X)&&float.IsFinite(c.Y)&&float.IsFinite(c.Z)&&c.X>=0&&c.X<=16)?colors:null;
        }catch{return null;}
    }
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
