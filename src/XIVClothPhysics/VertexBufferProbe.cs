using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
namespace XIVClothPhysics;

// P3 (0.5.45 probe, 0.5.46 write path). ClientStructs documents no vertex-buffer
// field on ModelResourceHandle, so the handle's memory is scanned for pointers
// to Direct3D objects (their vtable lies inside d3d11.dll). The 0.5.45 probe
// found every LOD's vertex buffer this way; they are IMMUTABLE (cannot be
// updated), so 0.5.46 swaps the pointer for a copy that can be.
internal sealed unsafe partial class SkeletonProbe {
    [StructLayout(LayoutKind.Sequential)]
    internal struct BufferDesc { public uint ByteWidth,Usage,BindFlags,CPUAccessFlags,MiscFlags,StructureByteStride; }
    static readonly Guid BufferIid=new("48570b85-d1ee-4fcd-a250-eb350722b037");// IID_ID3D11Buffer
    internal readonly record struct D3DRef(string Where,nint Slot,nint Object);
    static nint VtSlot(nint obj,int index)=>((nint*)*(nint*)obj)[index];
    internal static uint ComRelease(nint obj)=>((delegate* unmanaged[Stdcall]<nint,uint>)VtSlot(obj,2))(obj);
    internal static uint ComAddRef(nint obj)=>((delegate* unmanaged[Stdcall]<nint,uint>)VtSlot(obj,1))(obj);
    static (nint Lo,nint Hi)? D3DRange(){
        var module=Process.GetCurrentProcess().Modules.Cast<ProcessModule>().FirstOrDefault(m=>m.ModuleName.Equals("d3d11.dll",StringComparison.OrdinalIgnoreCase));
        return module==null?null:(module.BaseAddress,module.BaseAddress+module.ModuleMemorySize);
    }
    static bool Plausible(nint p)=>p>0x10000&&p<0x7FFF_FFFF_FFFF&&(p&7)==0;
    internal static nint ModelHandle(nint actor,int slot){
        if(slot<0||slot>4||!Read<GameObject>(actor,out var obj)||obj.DrawObject==null)return 0;
        if(!Read<CharacterBase>((nint)obj.DrawObject,out var ch)||ch.SlotCount<=slot||ch.SlotCount>32||!ArrayRead<nint>((nint)ch.Models,ch.SlotCount,out var slots))return 0;
        if(!Read<Model>(slots[slot],out var m)||m.ModelResourceHandle==null)return 0;
        return (nint)m.ModelResourceHandle;
    }
    internal static int ActorRace(nint actor)=>Read<GameObject>(actor,out var obj)&&obj.DrawObject!=null&&Read<Human>((nint)obj.DrawObject,out var h)&&h.RaceSexId>=101&&h.RaceSexId<=2001?h.RaceSexId:0;
    internal static bool HandleAlive(nint handle)=>Read<ResourceHandle>(handle,out var rh)&&rh.RefCount>0;
    internal static bool ReadPointer(nint address,out nint value)=>Read<nint>(address,out value);
    // Every pointer slot within three hops of the handle whose target has a
    // d3d11.dll vtable. Slot = the address holding the pointer.
    static List<D3DRef> ScanD3D(nint handle,nint lo,nint hi){
        bool InD3D(nint p)=>p>=lo&&p<hi;
        var found=new List<D3DRef>();var slots=new HashSet<nint>();
        void Add(string where,nint slot,nint obj){if(slots.Add(slot))found.Add(new(where,slot,obj));}
        if(!ArrayRead<nint>(handle,0x400/8,out var words))return found;
        for(int i=0;i<words.Length;i++){
            nint p=words[i];if(!Plausible(p))continue;
            if(Read<nint>(p,out var v)&&InD3D(v)){Add($"handle+0x{i*8:X}",handle+i*8,p);continue;}
            if(!ArrayRead<nint>(p,0x100/8,out var inner))continue;
            for(int k=0;k<inner.Length;k++){
                nint q=inner[k];if(!Plausible(q)||!Read<nint>(q,out var w))continue;
                if(InD3D(w))Add($"handle+0x{i*8:X} -> +0x{k*8:X}",p+k*8,q);
                else if(ArrayRead<nint>(q,0x80/8,out var third))
                    for(int j=0;j<third.Length;j++){nint r=third[j];if(Plausible(r)&&Read<nint>(r,out var x)&&InD3D(x))Add($"handle+0x{i*8:X} -> +0x{k*8:X} -> +0x{j*8:X}",q+j*8,r);}
            }
        }
        return found;
    }
    // QueryInterface/GetDesc/Release only. sameObject: the slot holds the
    // ID3D11Buffer interface itself (required before swapping it).
    internal static bool BufferInfo(nint obj,nint lo,nint hi,out BufferDesc desc,out bool sameObject){
        desc=default;sameObject=false;
        bool InD3D(nint p)=>p>=lo&&p<hi;
        if(!Read<nint>(obj,out var vtbl)||!InD3D(vtbl)||!ArrayRead<nint>(vtbl,3,out var vt)||!vt.All(InD3D)||vt.Distinct().Count()!=3)return false;
        nint buffer=0;var iid=BufferIid;
        int hr=((delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)vt[0])(obj,&iid,&buffer);
        if(hr<0||buffer==0)return false;
        try{
            BufferDesc d;((delegate* unmanaged[Stdcall]<nint,BufferDesc*,void>)VtSlot(buffer,10))(buffer,&d);
            desc=d;sameObject=buffer==obj;return true;
        }finally{ComRelease(buffer);}
    }
    internal static List<string> ProbeVertexBuffers(nint actor,int slot,uint[] vertexSizes,uint[] indexSizes){
        var lines=new List<string>();
        if(D3DRange() is not {} range){lines.Add("d3d11.dll not loaded");return lines;}
        var (lo,hi)=range;
        nint handle=ModelHandle(actor,slot);
        if(handle==0){lines.Add("Render model unavailable");return lines;}
        lines.Add($"slot {slot} | MDL vertex buffers [{string.Join(",",vertexSizes)}] index buffers [{string.Join(",",indexSizes)}] | d3d11 {lo:X}+{hi-lo:X}");
        var seen=new HashSet<nint>();
        foreach(var r in ScanD3D(handle,lo,hi)){
            if(!seen.Add(r.Object))continue;
            if(!BufferInfo(r.Object,lo,hi,out var desc,out _)){lines.Add($"{r.Where}: D3D object (not a buffer)");continue;}
            string kind=(desc.BindFlags&1)!=0?"VERTEX":(desc.BindFlags&2)!=0?"INDEX":$"bind {desc.BindFlags:X}";
            string usage=desc.Usage switch{0=>"DEFAULT",1=>"IMMUTABLE",2=>"DYNAMIC",3=>"STAGING",_=>desc.Usage.ToString()};
            int vl=Array.FindIndex(vertexSizes,s=>GpuVertexPatch.MatchesLod(desc.ByteWidth,s)),il=Array.FindIndex(indexSizes,s=>GpuVertexPatch.MatchesLod(desc.ByteWidth,s));
            string match=(desc.BindFlags&1)!=0&&vl>=0?$" <= LOD{vl} vertex buffer":(desc.BindFlags&2)!=0&&il>=0?$" <= LOD{il} index buffer":"";
            lines.Add($"{r.Where}: ID3D11Buffer {kind} {desc.ByteWidth} bytes, usage {usage}, CPU access {desc.CPUAccessFlags:X}{match}");
        }
        if(lines.Count==1)lines.Add("No Direct3D objects found within three hops of the model resource handle");
        return lines;
    }
    // The one vertex buffer of this LOD and every slot that points at it.
    internal static string? LocateVertexBuffer(nint actor,int slot,uint mdlSize,out nint handle,out nint buffer,out nint[] slots,out BufferDesc desc){
        buffer=0;slots=[];desc=default;handle=ModelHandle(actor,slot);
        if(D3DRange() is not {} range)return "d3d11.dll not loaded";
        var (lo,hi)=range;
        if(handle==0)return "Render model unavailable";
        var refs=ScanD3D(handle,lo,hi);
        var candidates=new Dictionary<nint,BufferDesc>();
        foreach(var r in refs){
            if(candidates.ContainsKey(r.Object))continue;
            if(BufferInfo(r.Object,lo,hi,out var d,out bool same)&&same&&(d.BindFlags&1)!=0&&GpuVertexPatch.MatchesLod(d.ByteWidth,mdlSize))candidates[r.Object]=d;
        }
        if(candidates.Count==0)return $"No vertex buffer of {mdlSize} bytes (or {GpuVertexPatch.Aligned(mdlSize)}) found";
        if(candidates.Count>1)return $"{candidates.Count} vertex buffers match {mdlSize} bytes; refusing to guess";
        var (b,dd)=candidates.First();buffer=b;desc=dd;
        slots=refs.Where(r=>r.Object==b).Select(r=>r.Slot).Distinct().ToArray();
        return null;
    }
}

// Owns one swapped vertex buffer. The game's IMMUTABLE buffer is copied into
// a DEFAULT buffer of the same size and flags, and the game's pointer slot is
// changed to the copy; the copy can then be rewritten with UpdateSubresource.
// Context calls must run on the Present thread (UiBuilder.Draw), like ImGui.
internal sealed unsafe class GpuVertexSwap {
    [StructLayout(LayoutKind.Sequential)] struct SubresourceData { public void* Memory; public uint Pitch,SlicePitch; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public void* Data; public uint Row,Depth; }
    public readonly nint Handle,Original;public readonly nint[] Slots;public readonly int Lod;public readonly uint ByteWidth;
    public readonly byte[] Baseline;
    nint replacement,device,context;
    public bool Active=>replacement!=0;
    public int Uploads;
    static nint Vt(nint obj,int i)=>((nint*)*(nint*)obj)[i];
    GpuVertexSwap(nint handle,nint original,nint[] slots,int lod,uint byteWidth,byte[] baseline,nint device,nint context){
        Handle=handle;Original=original;Slots=slots;Lod=lod;ByteWidth=byteWidth;Baseline=baseline;this.device=device;this.context=context;
    }
    static void DeviceAndContext(nint buffer,out nint device,out nint context){
        nint d=0,c=0;
        ((delegate* unmanaged[Stdcall]<nint,nint*,void>)Vt(buffer,3))(buffer,&d);           // ID3D11DeviceChild::GetDevice
        if(d==0)throw new InvalidOperationException("GetDevice failed");
        ((delegate* unmanaged[Stdcall]<nint,nint*,void>)Vt(d,40))(d,&c);                    // ID3D11Device::GetImmediateContext
        if(c==0){SkeletonProbe.ComRelease(d);throw new InvalidOperationException("GetImmediateContext failed");}
        device=d;context=c;
    }
    static nint CreateBuffer(nint device,SkeletonProbe.BufferDesc desc,byte[]? initial){
        nint result=0;int hr;
        if(initial==null)hr=((delegate* unmanaged[Stdcall]<nint,SkeletonProbe.BufferDesc*,SubresourceData*,nint*,int>)Vt(device,3))(device,&desc,null,&result);
        else fixed(byte* p=initial){
            var data=new SubresourceData{Memory=p};
            hr=((delegate* unmanaged[Stdcall]<nint,SkeletonProbe.BufferDesc*,SubresourceData*,nint*,int>)Vt(device,3))(device,&desc,&data,&result);
        }
        if(hr<0||result==0)throw new InvalidOperationException($"CreateBuffer failed (0x{hr:X8})");
        return result;
    }
    // GPU -> CPU copy through a STAGING buffer (CopyResource + Map READ).
    static byte[] ReadBack(nint device,nint context,nint source,SkeletonProbe.BufferDesc desc){
        var stagingDesc=new SkeletonProbe.BufferDesc{ByteWidth=desc.ByteWidth,Usage=3,BindFlags=0,CPUAccessFlags=0x20000,MiscFlags=0,StructureByteStride=0};
        nint staging=CreateBuffer(device,stagingDesc,null);
        try{
            ((delegate* unmanaged[Stdcall]<nint,nint,nint,void>)Vt(context,47))(context,staging,source);  // CopyResource
            Mapped mapped;
            int hr=((delegate* unmanaged[Stdcall]<nint,nint,uint,int,uint,Mapped*,int>)Vt(context,14))(context,staging,0,1,0,&mapped); // Map READ
            if(hr<0||mapped.Data==null)throw new InvalidOperationException($"Map failed (0x{hr:X8})");
            try{return new ReadOnlySpan<byte>(mapped.Data,(int)desc.ByteWidth).ToArray();}
            finally{((delegate* unmanaged[Stdcall]<nint,nint,uint,void>)Vt(context,15))(context,staging,0);}// Unmap
        }finally{SkeletonProbe.ComRelease(staging);}
    }
    // Read-only check: the game's buffer content vs the MDL LOD vertex data.
    public static string Verify(nint actor,int slot,int lod,uint mdlSize,byte[] mdl){
        var why=SkeletonProbe.LocateVertexBuffer(actor,slot,mdlSize,out _,out var buffer,out var slots,out var desc);
        if(why!=null)return why;
        DeviceAndContext(buffer,out var device,out var context);
        try{
            var gpu=ReadBack(device,context,buffer,desc);
            int bad=GpuVertexPatch.FirstMismatch(gpu,mdl);
            string usage=desc.Usage switch{0=>"DEFAULT",1=>"IMMUTABLE",2=>"DYNAMIC",_=>desc.Usage.ToString()};
            return bad<0?$"LOD{lod}: GPU buffer {desc.ByteWidth} bytes ({usage}, {slots.Length} pointer slot) holds exactly the MDL vertex data ({mdlSize} bytes). Ready for the swap test."
                :$"LOD{lod}: GPU buffer differs from the MDL at byte {bad} of {mdlSize} ({usage}, {slots.Length} slot). Swap is refused.";
        }finally{SkeletonProbe.ComRelease(context);SkeletonProbe.ComRelease(device);}
    }
    public static GpuVertexSwap Create(nint actor,int slot,int lod,uint mdlSize,byte[] mdl){
        var why=SkeletonProbe.LocateVertexBuffer(actor,slot,mdlSize,out var handle,out var original,out var slots,out var desc);
        if(why!=null)throw new InvalidOperationException(why);
        if(slots.Length is <1 or >4)throw new InvalidOperationException($"Unexpected pointer slot count {slots.Length}");
        DeviceAndContext(original,out var device,out var context);
        bool keep=false;nint copy=0;
        try{
            var gpu=ReadBack(device,context,original,desc);
            int bad=GpuVertexPatch.FirstMismatch(gpu,mdl);
            if(bad>=0)throw new InvalidOperationException($"GPU data differs from the MDL at byte {bad}; refusing to swap");
            var copyDesc=desc;copyDesc.Usage=0;copyDesc.CPUAccessFlags=0;   // DEFAULT: UpdateSubresource allowed
            copy=CreateBuffer(device,copyDesc,gpu);
            SkeletonProbe.ComAddRef(original);   // ours, so the pointer stays valid for the restore
            SkeletonProbe.ComAddRef(copy);       // ours; the creation reference goes to the game's slot
            var done=new List<nint>();
            foreach(var s in slots){
                if(Interlocked.CompareExchange(ref *(long*)s,(long)copy,(long)original)!=(long)original){
                    foreach(var d in done)Interlocked.CompareExchange(ref *(long*)d,(long)original,(long)copy);
                    SkeletonProbe.ComRelease(copy);SkeletonProbe.ComRelease(original);
                    throw new InvalidOperationException("Pointer slot changed during the swap");
                }
                done.Add(s);
            }
            var swap=new GpuVertexSwap(handle,original,slots,lod,desc.ByteWidth,gpu,device,context){replacement=copy};
            keep=true;copy=0;return swap;
        }finally{
            if(copy!=0)SkeletonProbe.ComRelease(copy);
            if(!keep){SkeletonProbe.ComRelease(context);SkeletonProbe.ComRelease(device);}
        }
    }
    // The game still uses our copy: same live handle, every slot still ours.
    public bool StillOurs()=>replacement!=0&&SkeletonProbe.HandleAlive(Handle)&&Slots.All(s=>SkeletonProbe.ReadPointer(s,out var v)&&v==replacement);
    public void Upload(byte[] data){
        if(replacement==0||data.Length!=Baseline.Length)return;
        fixed(byte* p=data)((delegate* unmanaged[Stdcall]<nint,nint,uint,void*,void*,uint,uint,void>)Vt(context,48))(context,replacement,0,null,p,0,0); // UpdateSubresource
        Uploads++;
    }
    // Put the game's buffer back. If the game already dropped the model, the
    // slots are left alone and only our own references are released.
    public bool Restore(){
        if(replacement==0)return true;
        bool restored=false;
        if(SkeletonProbe.HandleAlive(Handle)&&Slots.All(s=>SkeletonProbe.ReadPointer(s,out var v)&&v==replacement)){
            foreach(var s in Slots)Interlocked.CompareExchange(ref *(long*)s,(long)Original,(long)replacement);
            SkeletonProbe.ComRelease(replacement);   // the reference the game's slot held
            restored=true;
        }
        SkeletonProbe.ComRelease(replacement);SkeletonProbe.ComRelease(Original);
        SkeletonProbe.ComRelease(context);SkeletonProbe.ComRelease(device);
        replacement=0;context=0;device=0;
        return restored;
    }
}
