using System.Diagnostics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
namespace XIVClothPhysics;

// P3 step 1 (0.5.45): READ-ONLY probe for the GPU buffers behind the worn
// model. ClientStructs documents no vertex-buffer field on ModelResourceHandle,
// so the handle's memory is scanned for pointers to Direct3D objects (their
// vtable lies inside d3d11.dll); real D3D buffers are then asked for their
// description (QueryInterface + GetDesc, both read-only) and matched against
// the vertex/index buffer sizes in the loaded MDL. Nothing is written.
internal sealed unsafe partial class SkeletonProbe {
    [StructLayout(LayoutKind.Sequential)]
    struct BufferDesc { public uint ByteWidth,Usage,BindFlags,CPUAccessFlags,MiscFlags,StructureByteStride; }
    static readonly Guid BufferIid=new("48570b85-d1ee-4fcd-a250-eb350722b037");// IID_ID3D11Buffer
    internal static List<string> ProbeVertexBuffers(nint actor,int slot,uint[] vertexSizes,uint[] indexSizes){
        var lines=new List<string>();
        var module=Process.GetCurrentProcess().Modules.Cast<ProcessModule>().FirstOrDefault(m=>m.ModuleName.Equals("d3d11.dll",StringComparison.OrdinalIgnoreCase));
        if(module==null){lines.Add("d3d11.dll not loaded");return lines;}
        nint lo=module.BaseAddress,hi=module.BaseAddress+module.ModuleMemorySize;
        bool InD3D(nint p)=>p>=lo&&p<hi;
        bool Plausible(nint p)=>p>0x10000&&p<0x7FFF_FFFF_FFFF&&(p&7)==0;
        if(slot<0||slot>4||!Read<GameObject>(actor,out var obj)||obj.DrawObject==null){lines.Add("Invalid actor or slot");return lines;}
        if(!Read<CharacterBase>((nint)obj.DrawObject,out var ch)||ch.SlotCount<=slot||ch.SlotCount>32||!ArrayRead<nint>((nint)ch.Models,ch.SlotCount,out var slots)){lines.Add("Model slots unavailable");return lines;}
        if(!Read<Model>(slots[slot],out var m)||m.ModelResourceHandle==null){lines.Add("Render model unavailable");return lines;}
        nint handle=(nint)m.ModelResourceHandle;
        lines.Add($"slot {slot} | MDL vertex buffers [{string.Join(",",vertexSizes)}] index buffers [{string.Join(",",indexSizes)}] | d3d11 {lo:X}+{module.ModuleMemorySize:X}");
        var seen=new HashSet<nint>();
        void Report(string where,nint obj){
            if(!seen.Add(obj))return;
            // Only call into objects whose first three vtable slots (QueryInterface,
            // AddRef, Release) are distinct functions inside d3d11.dll.
            if(!Read<nint>(obj,out var vtbl)||!InD3D(vtbl)||!ArrayRead<nint>(vtbl,3,out var slotsVt)||
               !slotsVt.All(InD3D)||slotsVt.Distinct().Count()!=3){return;}
            nint buffer=0;var iid=BufferIid;
            int hr=((delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)slotsVt[0])(obj,&iid,&buffer);
            if(hr<0||buffer==0){lines.Add($"{where}: D3D object (not a buffer)");return;}
            try{
                BufferDesc desc;nint bvt=*(nint*)buffer;
                ((delegate* unmanaged[Stdcall]<nint,BufferDesc*,void>)(((nint*)bvt)[10]))(buffer,&desc);
                string kind=(desc.BindFlags&1)!=0?"VERTEX":(desc.BindFlags&2)!=0?"INDEX":$"bind {desc.BindFlags:X}";
                string usage=desc.Usage switch{0=>"DEFAULT",1=>"IMMUTABLE",2=>"DYNAMIC",3=>"STAGING",_=>desc.Usage.ToString()};
                int vl=Array.IndexOf(vertexSizes,desc.ByteWidth),il=Array.IndexOf(indexSizes,desc.ByteWidth);
                string match=vl>=0?$" <= matches LOD{vl} vertex buffer":il>=0?$" <= matches LOD{il} index buffer":"";
                lines.Add($"{where}: ID3D11Buffer {kind} {desc.ByteWidth} bytes, usage {usage}, CPU access {desc.CPUAccessFlags:X}{match}");
            }finally{((delegate* unmanaged[Stdcall]<nint,uint>)(((nint*)*(nint*)buffer)[2]))(buffer);}
        }
        // Level 1: the handle itself; level 2: one hop through each pointer it holds.
        if(!ArrayRead<nint>(handle,0x400/8,out var words)){lines.Add("Handle unreadable");return lines;}
        for(int i=0;i<words.Length;i++){
            nint p=words[i];if(!Plausible(p))continue;
            if(Read<nint>(p,out var v)&&InD3D(v)){Report($"handle+0x{i*8:X}",p);continue;}
            if(!ArrayRead<nint>(p,0x100/8,out var inner))continue;
            for(int k=0;k<inner.Length;k++){
                nint q=inner[k];if(!Plausible(q)||!Read<nint>(q,out var w))continue;
                if(InD3D(w))Report($"handle+0x{i*8:X} -> +0x{k*8:X}",q);
                else if(ArrayRead<nint>(q,0x80/8,out var third))// pointer arrays (per-LOD buffer lists)
                    for(int j=0;j<third.Length;j++){nint r=third[j];if(Plausible(r)&&Read<nint>(r,out var x)&&InD3D(x))Report($"handle+0x{i*8:X} -> +0x{k*8:X} -> +0x{j*8:X}",r);}
            }
        }
        if(lines.Count==1)lines.Add("No Direct3D objects found within three hops of the model resource handle");
        return lines;
    }
}

public sealed partial class Plugin {
    uint[] loadedVertexBufferSizes=[],loadedIndexBufferSizes=[];
    List<string> vertexProbeReport=[];
    void DrawVertexBufferProbe(){
        if(!ImGui.CollapsingHeader(T("P3 研究：GPU 頂點緩衝探測（唯讀，0.5.45）","P3 research: GPU vertex buffer probe (read-only, 0.5.45)")))return;
        ImGui.TextWrapped(T("只讀取記憶體並詢問 Direct3D 緩衝的描述，不寫入任何東西。請先載入角色身上的衣服，再按下方按鈕，把結果複製給 Claude。",
            "Reads memory and asks Direct3D buffers for their description only; nothing is written. Load the worn garment first, then press the button and send the result to Claude."));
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
}
