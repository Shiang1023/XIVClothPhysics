using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using System.Text;
namespace XIVClothPhysics;

internal sealed unsafe partial class SkeletonProbe {
    // Taiwan layout pinned to e95eb0de74e54be840b15097ef65b6b252ba3c6f.
    // ReadProcessMemory only: no native virtual calls, retained native pointers, GPU access, or writes.
    internal sealed record RenderMaterialSample(int Index,string Name,string Shader);
    internal sealed record MeshResourceSample(string Name,int Slot,uint RefCount,byte LoadState,uint FileSize,uint FileSize2,uint FileSize3,
        int Bones,int Materials,uint AttributeMask,uint ShapeMask,int LocalSlotRefs,byte[] Prefix,RenderMaterialSample[] MaterialSamples, RenderCallbacks? Callbacks);
    internal sealed record RenderCallbacks(string Model, string Material);
    // Capture only during an explicit C2/C3 request. Callback addresses never leave the sample.
    static string DescribeCallback(ModelRenderer.Callback* first, ModelRenderer.Callback* second, nint draw){
        if(first!=second)return "changed";
        if(first==null)return "absent";
        if(!Read<ModelRenderer.Callback>((nint)first,out var a)||
           !Read<ModelRenderer.Callback>((nint)second,out var b))return "unreadable";
        if(a.Function!=b.Function||a.ThisArg!=b.ThisArg||a.SubFunction!=b.SubFunction)return "changed";
        string context=a.ThisArg==null?"none":(nint)a.ThisArg==draw?"selected draw object":"other";
        return $"function {(a.Function==null?"absent":"present")}, context {context}, subfunction {(a.SubFunction==null?"absent":"present")}";
    }
    static bool ReadResourceName(nint addr,ResourceHandle handle,out string name){
        name="";
        var s=handle.FileName;
        if(s.Length==0||s.Length>1024||s.Capacity<s.Length||s.Capacity>16*1024*1024)return false;
        if(s.Capacity<16&&s.Capacity!=15)return false;
        // MSVC std::string inline storage at ResourceHandle + 0x48 when capacity=15.
        nint buffer=s.Capacity==15?addr+0x48:(nint)s.BufferPtr;
        if(!ArrayRead<byte>(buffer,(int)s.Length,out var bytes))return false;
        try{name=MeshResourceEvidence.DecodeName(bytes);return true;}catch{return false;}
    }
    // Only documented pointers in the pinned Taiwan structures. Failed material reads do not guess names.
    static RenderMaterialSample[] SampleMaterials(Model model){
        if(model.MaterialCount<1||model.MaterialCount>128||!ArrayRead<nint>((nint)model.Materials,model.MaterialCount,out var slots))return [];
        var result=new List<RenderMaterialSample>();
        for(int i=0;i<slots.Length;i++){
            string name="unknown",shader="unknown";
            if(Read<Material>(slots[i],out var mat)&&mat.MaterialResourceHandle!=null){
                nint addr=(nint)mat.MaterialResourceHandle;
                if(Read<ResourceHandle>(addr,out var rh)&&rh.RefCount>0&&ReadResourceName(addr,rh,out var n))name=n;
                if(Read<MaterialResourceHandle>(addr,out var mr)&&mr.ShaderPackageResourceHandle!=null){
                    nint sh=(nint)mr.ShaderPackageResourceHandle;
                    if(Read<ResourceHandle>(sh,out var sr)&&sr.RefCount>0&&ReadResourceName(sh,sr,out var sn))shader=sn;
                }
            }
            result.Add(new(i,name,shader));
        }
        if(!ArrayRead<nint>((nint)model.Materials,model.MaterialCount,out var again)||!slots.SequenceEqual(again))return [];
        return result.ToArray();
    }
    internal static MeshResourceSample? SampleMeshResource(nint player,int slot,out string status,bool includeCallbacks=false){
        status="Unavailable";
        try{
            if(typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString()!="13.0.0.16"){status="Unsupported Dalamud assembly";return null;}
            if(slot<0||slot>4||!Read<GameObject>(player,out var obj)||obj.DrawObject==null){status="Invalid player or slot";return null;}
            nint draw=(nint)obj.DrawObject;
            if(!Read<Human>(draw,out var human)||human.RaceSexId<101||human.RaceSexId>2001||human.SlotNeedsUpdateBitfield!=0||
               !Read<CharacterBase>(draw,out var ch)||ch.Skeleton==null||ch.SlotCount<=slot||ch.SlotCount>32||
               !ArrayRead<nint>((nint)ch.Models,ch.SlotCount,out var slots)){status="Equipment is changing or model slots unavailable";return null;}
            if(!Read<Model>(slots[slot],out var m)||m.SlotIndex!=(uint)slot||m.Skeleton!=ch.Skeleton||
               m.ModelResourceHandle==null||m.BoneCount<0||m.BoneCount>1024||m.MaterialCount<0||m.MaterialCount>128){status="Render model unavailable or identity mismatch";return null;}
            nint resource=(nint)m.ModelResourceHandle;
            if(!Read<ResourceHandle>(resource,out var rh)||rh.RefCount==0||!Read<ModelResourceHandle>(resource,out var mdl)||
               !ReadResourceName(resource,rh,out var name)){status="Resource header/name unavailable";return null;}
            // ModelData is documented as StringTable, ModelHeader... It is NOT a vertex buffer.
            byte[] prefix=[];
            if(mdl.ModelData!=null&&ArrayRead<byte>((nint)mdl.ModelData,MeshResourceEvidence.PrefixSize,out var bytes))prefix=bytes;
            var materialSamples=SampleMaterials(m);
            int refs=0;bool complete=true;
            foreach(var ptr in slots){
                if(ptr==0)continue;
                if(!Read<Model>(ptr,out var other)){complete=false;continue;}
                if((nint)other.ModelResourceHandle==resource)refs++;
            }
            if(!Read<GameObject>(player,out var again)||again.DrawObject!=obj.DrawObject||
               !Read<Human>(draw,out var h2)||h2.RaceSexId!=human.RaceSexId||h2.SlotNeedsUpdateBitfield!=0||
               !Read<CharacterBase>(draw,out var ch2)||ch2.Skeleton!=ch.Skeleton||ch2.Models!=ch.Models||ch2.SlotCount!=ch.SlotCount||
               !ArrayRead<nint>((nint)ch2.Models,ch2.SlotCount,out var slots2)||!slots.SequenceEqual(slots2)||
               !Read<Model>(slots2[slot],out var m2)||m2.ModelResourceHandle!=m.ModelResourceHandle||m2.SlotIndex!=m.SlotIndex||
               m2.Materials!=m.Materials||m2.Skeleton!=m.Skeleton||m2.BoneCount!=m.BoneCount||m2.MaterialCount!=m.MaterialCount||
               m2.EnabledAttributeIndexMask!=m.EnabledAttributeIndexMask||m2.EnabledShapeKeyIndexMask!=m.EnabledShapeKeyIndexMask||
               !Read<ResourceHandle>(resource,out var r2)||r2.Id!=rh.Id||r2.LoadState!=rh.LoadState||r2.RefCount==0||
               r2.FileSize!=rh.FileSize||r2.FileSize2!=rh.FileSize2||r2.FileSize3!=rh.FileSize3||
               !Read<ModelResourceHandle>(resource,out var mdl2)||mdl2.ModelData!=mdl.ModelData||
               !ReadResourceName(resource,r2,out var name2)||name!=name2){
                status="Snapshot changed; retry while standing still";return null;
            }
            if(prefix.Length>0&&(!ArrayRead<byte>((nint)mdl2.ModelData,MeshResourceEvidence.PrefixSize,out var second)||!prefix.SequenceEqual(second))){
                status="Metadata changed during snapshot; retry";return null;
            }
            if(!materialSamples.SequenceEqual(SampleMaterials(m2)))materialSamples=[];
            RenderCallbacks? callbacks=null;
            if(includeCallbacks){
                callbacks=new(DescribeCallback(m.RenderModelCallback,m2.RenderModelCallback,draw),
                    DescribeCallback(m.RenderMaterialCallback,m2.RenderMaterialCallback,draw));
                if(!Read<GameObject>(player,out var finalActor)||finalActor.DrawObject!=obj.DrawObject||
                   !Read<CharacterBase>(draw,out var finalDraw)||finalDraw.Models!=ch.Models||finalDraw.SlotCount!=ch.SlotCount||
                   !ArrayRead<nint>((nint)finalDraw.Models,finalDraw.SlotCount,out var finalSlots)||finalSlots[slot]!=slots[slot]||
                   !Read<Model>(finalSlots[slot],out var finalModel)||finalModel.ModelResourceHandle!=m.ModelResourceHandle||
                   finalModel.RenderModelCallback!=m2.RenderModelCallback||finalModel.RenderMaterialCallback!=m2.RenderMaterialCallback){
                    status="Render model changed during callback sample";return null;
                }
            }
            status="Render resource snapshot captured (non-atomic)";
            return new(name,slot,r2.RefCount,r2.LoadState,r2.FileSize,r2.FileSize2,r2.FileSize3,m.BoneCount,m.MaterialCount,
                m.EnabledAttributeIndexMask,m.EnabledShapeKeyIndexMask,complete?refs:-1,prefix,materialSamples,callbacks);
        }catch(Exception ex){status="Resource probe skipped: "+ex.GetType().Name;return null;}
    }
}
