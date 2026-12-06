#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <d3d11.h>
#include <dxgi.h>
#include <d3dcompiler.h>
#include <wrl/client.h>
#include <DirectXPackedVector.h>
#include <vector>
#include <array>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <fstream>
#include <stdexcept>
#include <filesystem>
#include <string>
#include <utility>
#include <cmath>
#include <algorithm>
#include <limits>
using Microsoft::WRL::ComPtr;
using DirectX::PackedVector::XMConvertFloatToHalf;
using DirectX::PackedVector::XMConvertHalfToFloat;
using Bytes=std::vector<uint8_t>;
constexpr UINT W=320,H=320;
void check(HRESULT hr,const char* what){if(FAILED(hr))throw std::runtime_error(std::string(what)+" HRESULT "+std::to_string(static_cast<unsigned>(hr)));}
void require(bool ok,const char* what){if(!ok)throw std::runtime_error(what);}
template<class T> void put(Bytes& b,size_t off,T x){require(off+sizeof(T)<=b.size(),"write range");std::memcpy(b.data()+off,&x,sizeof(T));}
template<class T> T get(const Bytes& b,size_t off){require(off+sizeof(T)<=b.size(),"read range");T x;std::memcpy(&x,b.data()+off,sizeof(T));return x;}
struct Lab {
    ComPtr<ID3D11Device> device;ComPtr<ID3D11DeviceContext> ctx;
    ComPtr<ID3D11VertexShader> vs;ComPtr<ID3D11PixelShader> ps;
    ComPtr<ID3DBlob> vsCode;ComPtr<ID3D11RasterizerState> raster;
    ComPtr<ID3D11Texture2D> target,stage;ComPtr<ID3D11RenderTargetView> rtv;
    explicit Lab(bool warp){
        D3D_FEATURE_LEVEL level=D3D_FEATURE_LEVEL_11_0,got{};
        auto create=[&](D3D_DRIVER_TYPE t){return D3D11CreateDevice(nullptr,t,nullptr,0,&level,1,D3D11_SDK_VERSION,device.ReleaseAndGetAddressOf(),&got,ctx.ReleaseAndGetAddressOf());};
        if(warp)check(create(D3D_DRIVER_TYPE_WARP),"WARP device");
        else {auto hr=create(D3D_DRIVER_TYPE_HARDWARE);if(FAILED(hr)){check(create(D3D_DRIVER_TYPE_WARP),"WARP fallback");warp=true;}}
        std::cout<<"Driver: "<<(warp?"WARP software":"hardware")<<"\n";
        const char* shader=R"(struct V {float4 pos:POSITION;float4 color:COLOR;};
struct O {float4 pos:SV_POSITION;float4 color:COLOR;};
O VS(V v){O o;o.pos=float4(v.pos.xyz,1);o.color=v.color;return o;}
float4 PS(O o):SV_TARGET{return o.color;})";
        auto compile=[&](const char* entry,const char* profile){ComPtr<ID3DBlob> code,err;auto hr=D3DCompile(shader,std::strlen(shader),nullptr,nullptr,nullptr,entry,profile,0,0,&code,&err);if(FAILED(hr)&&err)std::cerr<<static_cast<const char*>(err->GetBufferPointer())<<"\n";check(hr,"shader compilation");return code;};
        vsCode=compile("VS","vs_5_0");auto pc=compile("PS","ps_5_0");
        check(device->CreateVertexShader(vsCode->GetBufferPointer(),vsCode->GetBufferSize(),nullptr,&vs),"VS");
        check(device->CreatePixelShader(pc->GetBufferPointer(),pc->GetBufferSize(),nullptr,&ps),"PS");
        D3D11_RASTERIZER_DESC rd{};rd.FillMode=D3D11_FILL_SOLID;rd.CullMode=D3D11_CULL_NONE;rd.DepthClipEnable=TRUE;
        check(device->CreateRasterizerState(&rd,&raster),"raster");
        D3D11_TEXTURE2D_DESC td{};td.Width=W;td.Height=H;td.MipLevels=1;td.ArraySize=1;td.Format=DXGI_FORMAT_R8G8B8A8_UNORM;td.SampleDesc.Count=1;td.Usage=D3D11_USAGE_DEFAULT;td.BindFlags=D3D11_BIND_RENDER_TARGET;
        check(device->CreateTexture2D(&td,nullptr,&target),"target");check(device->CreateRenderTargetView(target.Get(),nullptr,&rtv),"RTV");
        td.Usage=D3D11_USAGE_STAGING;td.BindFlags=0;td.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        check(device->CreateTexture2D(&td,nullptr,&stage),"staging texture");
    }
    ComPtr<ID3D11Buffer> buffer(const Bytes& b,UINT bind,D3D11_USAGE usage=D3D11_USAGE_DEFAULT){
        D3D11_BUFFER_DESC d{};d.ByteWidth=static_cast<UINT>(b.size());d.BindFlags=bind;d.Usage=usage;D3D11_SUBRESOURCE_DATA init{};init.pSysMem=b.data();
        ComPtr<ID3D11Buffer> p;check(device->CreateBuffer(&d,&init,&p),"buffer");return p;
    }
    Bytes read(ID3D11Buffer* p){
        D3D11_BUFFER_DESC d{};p->GetDesc(&d);d.BindFlags=0;d.MiscFlags=0;d.StructureByteStride=0;d.Usage=D3D11_USAGE_STAGING;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        ComPtr<ID3D11Buffer> temp;check(device->CreateBuffer(&d,nullptr,&temp),"staging VB/IB");ctx->CopyResource(temp.Get(),p);
        Bytes b(d.ByteWidth);D3D11_MAPPED_SUBRESOURCE m{};check(ctx->Map(temp.Get(),0,D3D11_MAP_READ,0,&m),"read buffer");std::memcpy(b.data(),m.pData,b.size());ctx->Unmap(temp.Get(),0);return b;
    }
    Bytes draw(ID3D11Buffer* vb,ID3D11Buffer* ib,bool half,bool readPixels=true,UINT clothIndices=0){
        UINT stride=half?16:20,offset=0;
        D3D11_INPUT_ELEMENT_DESC elements[]={{"POSITION",0,half?DXGI_FORMAT_R16G16B16A16_FLOAT:DXGI_FORMAT_R32G32B32_FLOAT,0,0,D3D11_INPUT_PER_VERTEX_DATA,0},{"COLOR",0,DXGI_FORMAT_R8G8B8A8_UNORM,0,half?8u:12u,D3D11_INPUT_PER_VERTEX_DATA,0}};
        ComPtr<ID3D11InputLayout> layout;check(device->CreateInputLayout(elements,2,vsCode->GetBufferPointer(),vsCode->GetBufferSize(),&layout),"input layout");
        ctx->IASetInputLayout(layout.Get());ctx->IASetVertexBuffers(0,1,&vb,&stride,&offset);ctx->IASetIndexBuffer(ib,DXGI_FORMAT_R16_UINT,0);ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        ctx->VSSetShader(vs.Get(),nullptr,0);ctx->PSSetShader(ps.Get(),nullptr,0);ctx->RSSetState(raster.Get());
        D3D11_VIEWPORT vp{0,0,float(W),float(H),0,1};ctx->RSSetViewports(1,&vp);
        auto view=rtv.Get();ctx->OMSetRenderTargets(1,&view,nullptr);const float bg[]={.07f,.08f,.10f,1};ctx->ClearRenderTargetView(view,bg);
        if(clothIndices)ctx->DrawIndexed(clothIndices,0,0);
        else {ctx->DrawIndexed(6,0,0);ctx->DrawIndexed(12,6,4);}
        ctx->OMSetRenderTargets(0,nullptr,nullptr);
        ID3D11Buffer* none=nullptr;ctx->IASetVertexBuffers(0,1,&none,&stride,&offset);ctx->IASetIndexBuffer(nullptr,DXGI_FORMAT_R16_UINT,0);
        if(!readPixels)return {};
        ctx->CopyResource(stage.Get(),target.Get());Bytes pixels(W*H*4);D3D11_MAPPED_SUBRESOURCE m{};check(ctx->Map(stage.Get(),0,D3D11_MAP_READ,0,&m),"read frame");
        for(UINT y=0;y<H;y++)std::memcpy(pixels.data()+y*W*4,static_cast<uint8_t*>(m.pData)+y*m.RowPitch,W*4);
        ctx->Unmap(stage.Get(),0);return pixels;
    }
};
void ppm(const std::filesystem::path& path,const Bytes& pixels){
    std::ofstream f(path,std::ios::binary);f<<"P6\n"<<W<<" "<<H<<"\n255\n";for(size_t i=0;i<pixels.size();i+=4)f.write(reinterpret_cast<const char*>(pixels.data()+i),3);require(bool(f),"image output");
}
// Two formats approximate the observed position layouts; all data is synthetic.
std::pair<Bytes,Bytes> geometry(bool half){
    const size_t stride=half?16:20,component=half?2:4;
    const std::array<std::array<float,2>,12> xy={{{-.22f,.70f},{.22f,.70f},{-.43f,-.08f},{.43f,-.08f},
      {-.24f,-.15f},{-.04f,-.15f},{-.24f,-.78f},{-.04f,-.78f},{.04f,-.15f},{.24f,-.15f},{.04f,-.78f},{.24f,-.78f}}};
    Bytes original(stride*xy.size(),0xA5);
    auto set=[&](Bytes& b,size_t o,float v){if(half)put(b,o,XMConvertFloatToHalf(v));else put(b,o,v);};
    for(size_t i=0;i<xy.size();i++){
        const auto o=i*stride;set(original,o,xy[i][0]);set(original,o+component,xy[i][1]);set(original,o+component*2,0);
        if(half)set(original,o+6,1);
        put(original,o+(half?8:12),i<4?uint32_t(0xFF60D580):uint32_t(0xFFF0A060));
    }
    const uint16_t ii[]={0,1,2,2,1,3,0,1,2,2,1,3,4,5,6,6,5,7};
    Bytes indices(sizeof(ii));std::memcpy(indices.data(),ii,sizeof(ii));
    return {std::move(original),std::move(indices)};
}
void run(Lab& lab,bool half,const std::filesystem::path& dir){
    const size_t stride=half?16:20,component=half?2:4;
    auto [original,indices]=geometry(half);
    auto set=[&](Bytes& b,size_t o,float v){if(half)put(b,o,XMConvertFloatToHalf(v));else put(b,o,v);};
    auto read=[&](const Bytes& b,size_t o){return half?XMConvertHalfToFloat(get<uint16_t>(b,o)):get<float>(b,o);};
    auto shared=lab.buffer(original,D3D11_BIND_VERTEX_BUFFER,D3D11_USAGE_IMMUTABLE);
    auto privateVb=lab.buffer(original,D3D11_BIND_VERTEX_BUFFER);
    auto ib=lab.buffer(indices,D3D11_BIND_INDEX_BUFFER,D3D11_USAGE_IMMUTABLE);
    auto baseline=lab.draw(shared.Get(),ib.Get(),half);
    require(lab.draw(privateVb.Get(),ib.Get(),half)==baseline,"private copy baseline mismatch");
    auto changed=original;std::vector<bool> writable(original.size(),false);
    // Only bottom skirt vertices move: 10 cm nominal lift in this synthetic coordinate system.
    for(size_t i:{2u,3u}){size_t o=i*stride+component;set(changed,o,read(original,o)+.10f);for(size_t j=0;j<component;j++)writable[o+j]=true;}
    for(size_t j=0;j<changed.size();j++)if(!writable[j])require(changed[j]==original[j],"protected byte changed");
    require(changed!=original,"no deformation");lab.ctx->UpdateSubresource(privateVb.Get(),0,nullptr,changed.data(),0,0);
    require(lab.read(privateVb.Get())==changed,"GPU copy readback mismatch");
    require(lab.read(shared.Get())==original,"shared original changed");
    require(lab.read(ib.Get())==indices,"index buffer changed");
    auto deformed=lab.draw(privateVb.Get(),ib.Get(),half);
    size_t diff=0,skin=0,cloth=0;
    auto isBlue=[](const Bytes& b,size_t i){return b[i]==0x60&&b[i+1]==0xA0&&b[i+2]==0xF0;};
    auto isGreen=[](const Bytes& b,size_t i){return b[i]==0x80&&b[i+1]==0xD5&&b[i+2]==0x60;};
    for(size_t i=0;i<baseline.size();i+=4){
        bool a=isBlue(baseline,i),b=isBlue(deformed,i);require(a==b,"skin pixel coverage changed");if(a)skin++;
        if(isGreen(baseline,i))cloth++;
        if(std::memcmp(baseline.data()+i,deformed.data()+i,4)!=0)diff++;
    }
    require(diff>100&&skin>100&&cloth>100,"insufficient rendered evidence");
    require(lab.draw(shared.Get(),ib.Get(),half)==baseline,"other instance changed");
    lab.ctx->UpdateSubresource(privateVb.Get(),0,nullptr,original.data(),0,0);
    require(lab.read(privateVb.Get())==original,"restore bytes mismatch");
    auto restored=lab.draw(privateVb.Get(),ib.Get(),half);require(restored==baseline,"restore image mismatch");
    auto prefix=half?"half4":"float3";
    ppm(dir/(std::string(prefix)+"-before.ppm"),baseline);ppm(dir/(std::string(prefix)+"-deformed.ppm"),deformed);ppm(dir/(std::string(prefix)+"-restored.ppm"),restored);
    std::cout<<"PASS "<<prefix<<" stride="<<stride<<" changed_pixels="<<diff<<" protected_skin_pixels="<<skin<<" protected bytes / shared buffer / indices / restore exact\n";
}


struct ClipFrame {float time;Bytes base,solved;};
struct Clip {UINT count;Bytes ib;std::vector<uint8_t> mask;std::vector<ClipFrame> frames;};
Clip parseClip(const Bytes& data){
    require(data.size()>=16&&data.size()<=16*1024*1024,"clip size");
    require(get<uint32_t>(data,0)==0x314C4343u,"clip magic");
    UINT n=get<uint32_t>(data,4),ni=get<uint32_t>(data,8),nf=get<uint32_t>(data,12);
    require(n>=3&&n<=12000&&ni>=3&&ni<=72000&&ni%3==0&&nf>=2&&nf<=40,"clip counts");
    require(data.size()==16+size_t(ni)*2+n+size_t(nf)*(4+size_t(n)*24),"clip exact length");
    size_t off=16;Clip clip{n,Bytes(data.begin()+off,data.begin()+off+2*ni),{},{}};
    for(UINT i=0;i<ni;i++)require(get<uint16_t>(clip.ib,i*2)<n,"clip index");
    off+=2*ni;clip.mask.assign(data.begin()+off,data.begin()+off+n);off+=n;
    require(std::all_of(clip.mask.begin(),clip.mask.end(),[](uint8_t m){return m<=1;})&&
        std::find(clip.mask.begin(),clip.mask.end(),1)!=clip.mask.end(),"clip mask");
    float last=-1;
    for(UINT f=0;f<nf;f++){
        float t=get<float>(data,off);off+=4;require(std::isfinite(t)&&t>last&&t<=10&&t>=0,"clip time");last=t;
        size_t size=size_t(n)*12;
        ClipFrame frame{t,Bytes(data.begin()+off,data.begin()+off+size),Bytes(data.begin()+off+size,data.begin()+off+2*size)};off+=2*size;
        for(UINT i=0;i<n;i++){
            if(!clip.mask[i])require(std::memcmp(frame.base.data()+i*12,frame.solved.data()+i*12,12)==0,"protected position changed");
            for(UINT j=0;j<3;j++){
                float a=get<float>(frame.base,i*12+j*4),b=get<float>(frame.solved,i*12+j*4);
                require(std::isfinite(a)&&std::isfinite(b)&&std::abs(a)<10&&std::abs(b)<10,"invalid clip coordinate");
            }
        }
        clip.frames.push_back(std::move(frame));
    }
    return clip;
}
Clip loadClip(const std::filesystem::path& path){
    auto size=std::filesystem::file_size(path);require(size>=16&&size<=16*1024*1024,"clip file size");
    Bytes bytes(static_cast<size_t>(size));std::ifstream f(path,std::ios::binary);
    f.read(reinterpret_cast<char*>(bytes.data()),static_cast<std::streamsize>(bytes.size()));require(bool(f),"clip read");
    return parseClip(bytes);
}
// Common orthographic camera for all clip frames; only position/color in
// the lab's owned float3 stream, not original game shader or materials.
struct ClipView {
    float minX=1e9f,maxX=-1e9f,minY=1e9f,maxY=-1e9f;
    explicit ClipView(const Clip& clip){
        for(const auto& f:clip.frames)for(const auto* bytes:{&f.base,&f.solved})for(UINT i=0;i<clip.count;i++){
            float x=.8660254f*get<float>(*bytes,i*12)+.5f*get<float>(*bytes,i*12+8),y=get<float>(*bytes,i*12+4);
            minX=std::min(minX,x);maxX=std::max(maxX,x);minY=std::min(minY,y);maxY=std::max(maxY,y);
        }
    }
    Bytes pack(const Bytes& src,const Clip& clip)const{
        Bytes vb(size_t(clip.count)*20,0xA5);float scale=1.6f/std::max(.05f,std::max(maxX-minX,maxY-minY));
        for(UINT i=0;i<clip.count;i++){
            float x=.8660254f*get<float>(src,i*12)+.5f*get<float>(src,i*12+8),y=get<float>(src,i*12+4);
            put(vb,i*20,(x-(minX+maxX)*.5f)*scale);put(vb,i*20+4,(y-(minY+maxY)*.5f)*scale);
            put(vb,i*20+8,.5f);put(vb,i*20+12,clip.mask[i]?uint32_t(0xFF60D580):uint32_t(0xFFF0A060));
        }
        return vb;
    }
};
void replayClip(Lab& lab,const Clip& clip,const std::filesystem::path& dir,bool requireMotion=false){
    std::filesystem::create_directories(dir);
    ClipView view(clip);auto initial=view.pack(clip.frames[0].base,clip);
    auto privateVb=lab.buffer(initial,D3D11_BIND_VERTEX_BUFFER);
    auto ib=lab.buffer(clip.ib,D3D11_BIND_INDEX_BUFFER,D3D11_USAGE_IMMUTABLE);
    UINT ni=static_cast<UINT>(clip.ib.size()/2);
    size_t changedFrames=0,changedPixels=0;
    for(size_t f=0;f<clip.frames.size();f++){
        auto a=view.pack(clip.frames[f].base,clip),b=view.pack(clip.frames[f].solved,clip);
        for(UINT i=0;i<clip.count;i++)for(UINT j=0;j<20;j++)
            if(!clip.mask[i]||j>=12)require(a[i*20+j]==b[i*20+j],"protected packed byte changed");
        auto shared=lab.buffer(a,D3D11_BIND_VERTEX_BUFFER,D3D11_USAGE_IMMUTABLE);
        auto baseline=lab.draw(shared.Get(),ib.Get(),false,true,ni);
        lab.ctx->UpdateSubresource(privateVb.Get(),0,nullptr,b.data(),0,0);
        require(lab.read(privateVb.Get())==b,"clip GPU upload mismatch");
        auto solved=lab.draw(privateVb.Get(),ib.Get(),false,true,ni);
        require(lab.read(shared.Get())==a&&lab.read(ib.Get())==clip.ib,"clip shared buffer changed");
        if(a!=b)changedFrames++;
        for(size_t i=0;i<solved.size();i+=4)if(std::memcmp(solved.data()+i,baseline.data()+i,4)!=0)changedPixels++;
        lab.ctx->UpdateSubresource(privateVb.Get(),0,nullptr,a.data(),0,0);
        require(lab.read(privateVb.Get())==a&&lab.draw(privateVb.Get(),ib.Get(),false,true,ni)==baseline,"clip restore mismatch");
        if(f==0||f==clip.frames.size()-1){ppm(dir/("clip-"+std::to_string(f)+"-baseline.ppm"),baseline);ppm(dir/("clip-"+std::to_string(f)+"-solved.ppm"),solved);}
    }
    if(requireMotion)require(changedFrames==clip.frames.size()&&changedPixels>0,"fixture motion not rendered");
    std::cout<<"PASS C1 private GPU replay frames="<<clip.frames.size()<<" vertices="<<clip.count<<" indices="<<ni
        <<" changed_frames="<<changedFrames<<" changed_pixels_total="<<changedPixels<<" protected bytes/shared/index/restore exact\n";
}
Clip fixtureClip(){
    const UINT n=4,ni=6,nf=2;Bytes b(16+ni*2+n+nf*(4+n*24),0);
    put(b,0,0x314C4343u);put(b,4,n);put(b,8,ni);put(b,12,nf);
    uint16_t indices[]={0,1,2,2,1,3};std::memcpy(b.data()+16,indices,sizeof(indices));
    size_t off=16+sizeof(indices);b[off+2]=b[off+3]=1;off+=n;
    for(UINT f=0;f<nf;f++){
        put(b,off,float(f)*.05f);off+=4;
        const float xyz[]={-.2f,.3f,0,.2f,.3f,0,-.4f,-.3f,0,.4f,-.3f,0};
        std::memcpy(b.data()+off,xyz,sizeof(xyz));off+=sizeof(xyz);
        std::memcpy(b.data()+off,xyz,sizeof(xyz));put(b,off+7*4,-.15f+float(f)*.04f);off+=sizeof(xyz);
    }
    auto clip=parseClip(b);
    auto bad=b;put(bad,16+ni*2+n+4+n*12,0.9f);
    bool rejected=false;try{parseClip(bad);}catch(...){rejected=true;}require(rejected,"clip protected vertex validation");
    bad=b;bad.pop_back();rejected=false;try{parseClip(bad);}catch(...){rejected=true;}require(rejected,"clip truncated validation");
    return clip;
}

LRESULT CALLBACK windowProc(HWND hwnd,UINT msg,WPARAM wp,LPARAM lp){
    if(msg==WM_CLOSE||(msg==WM_KEYDOWN&&wp==VK_ESCAPE)){DestroyWindow(hwnd);return 0;}
    if(msg==WM_DESTROY){PostQuitMessage(0);return 0;}
    return DefWindowProcW(hwnd,msg,wp,lp);
}
void captureLab(bool half,bool warp,const Clip* clip=nullptr){
    const auto inst=GetModuleHandleW(nullptr);
    WNDCLASSW wc{};wc.lpfnWndProc=windowProc;wc.hInstance=inst;wc.hCursor=LoadCursorW(nullptr,MAKEINTRESOURCEW(32512));wc.lpszClassName=L"XIVClothCaptureLab";
    require(RegisterClassW(&wc)!=0,"register window");
    constexpr DWORD style=WS_OVERLAPPED|WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX;
    RECT rect{0,0,LONG(W),LONG(H)};require(AdjustWindowRect(&rect,style,FALSE)!=0,"window rect");
    auto hwnd=CreateWindowExW(0,wc.lpszClassName,clip?L"C1 cloth replay - hold Space baseline, Esc exit":half?L"DX11 Capture Lab - Half4 (F12 capture, Esc exit)":L"DX11 Capture Lab - Float3 (F12 capture, Esc exit)",style,
        CW_USEDEFAULT,CW_USEDEFAULT,rect.right-rect.left,rect.bottom-rect.top,nullptr,nullptr,inst,nullptr);
    require(hwnd!=nullptr,"window");
    Lab lab(warp);
    ComPtr<IDXGIDevice> dxgi;check(lab.device.As(&dxgi),"DXGI device");
    ComPtr<IDXGIAdapter> adapter;check(dxgi->GetAdapter(&adapter),"adapter");
    ComPtr<IDXGIFactory> factory;check(adapter->GetParent(IID_PPV_ARGS(&factory)),"factory");
    DXGI_SWAP_CHAIN_DESC sd{};sd.BufferDesc.Width=W;sd.BufferDesc.Height=H;sd.BufferDesc.Format=DXGI_FORMAT_R8G8B8A8_UNORM;
    sd.SampleDesc.Count=1;sd.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;sd.BufferCount=1;sd.OutputWindow=hwnd;sd.Windowed=TRUE;sd.SwapEffect=DXGI_SWAP_EFFECT_DISCARD;
    ComPtr<IDXGISwapChain> swap;check(factory->CreateSwapChain(lab.device.Get(),&sd,&swap),"swapchain");
    ComPtr<ID3D11Texture2D> back;check(swap->GetBuffer(0,IID_PPV_ARGS(&back)),"backbuffer");
    auto [vertices,indices]=geometry(half);
    if(clip){indices=clip->ib;vertices=ClipView(*clip).pack(clip->frames.front().solved,*clip);}
    auto vb=lab.buffer(vertices,D3D11_BIND_VERTEX_BUFFER,clip?D3D11_USAGE_DEFAULT:D3D11_USAGE_IMMUTABLE);
    auto ib=lab.buffer(indices,D3D11_BIND_INDEX_BUFFER,D3D11_USAGE_IMMUTABLE);
    ShowWindow(hwnd,SW_SHOW);
    std::cout<<"Capture lab: "<<(half?"half4":"float3")<<"; two indexed draws per frame; close window or Esc to exit.\n";
    size_t clipIndex=0;ULONGLONG nextClip=GetTickCount64();bool showPhysics=true;
    ClipView clipView(clip?*clip:Clip{});
    bool running=true;while(running){
        MSG msg{};while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){
            if(msg.message==WM_QUIT){running=false;break;}TranslateMessage(&msg);DispatchMessageW(&msg);
        }
        if(!running)break;
        if(IsIconic(hwnd)){Sleep(50);continue;}
        if(clip&&GetTickCount64()>=nextClip){
            // Hold Space for baseline; release for solved. Both use the same frame.
            showPhysics=(GetAsyncKeyState(VK_SPACE)&0x8000)==0;
            auto packed=clipView.pack(showPhysics?clip->frames[clipIndex].solved:clip->frames[clipIndex].base,*clip);
            lab.ctx->UpdateSubresource(vb.Get(),0,nullptr,packed.data(),0,0);
            size_t next=(clipIndex+1)%clip->frames.size();
            float seconds=next?clip->frames[next].time-clip->frames[clipIndex].time:.05f;
            nextClip=GetTickCount64()+static_cast<ULONGLONG>(std::max(.01f,seconds)*1000);clipIndex=next;
        }
        lab.draw(vb.Get(),ib.Get(),half,false,clip?static_cast<UINT>(clip->ib.size()/2):0);
        lab.ctx->CopyResource(back.Get(),lab.target.Get());
        check(swap->Present(1,0),"present");
        Sleep(10);
    }
    lab.ctx->ClearState();lab.ctx->Flush();
}

int main(int argc,char** argv){
    try{bool warp=false,selfClip=false,playClip=false;std::filesystem::path clipPath;std::string captureMode;std::filesystem::path out="capture";for(int i=1;i<argc;i++){std::string a=argv[i];if(a=="--warp")warp=true;else if(a=="--capture-lab"&&i+1<argc)captureMode=argv[++i];else if(a=="--cloth-self-test")selfClip=true;else if((a=="--replay-cloth"||a=="--play-cloth")&&i+1<argc){playClip=a=="--play-cloth";clipPath=argv[++i];}else if(a=="--out"&&i+1<argc)out=argv[++i];else throw std::runtime_error("Usage: dx11-lab [--warp] [--out directory] [--capture-lab float3|half4] [--replay-cloth file | --play-cloth file | --cloth-self-test]");}
        if(selfClip||!clipPath.empty()){auto clip=selfClip?fixtureClip():loadClip(clipPath);if(playClip)captureLab(false,warp,&clip);else{Lab lab(warp);replayClip(lab,clip,out,selfClip);}return 0;}
        if(!captureMode.empty()){require(captureMode=="float3"||captureMode=="half4","invalid capture format");captureLab(captureMode=="half4",warp);return 0;}
        std::filesystem::create_directories(out);Lab lab(warp);run(lab,false,out);run(lab,true,out);std::cout<<"PASS all isolated DX11 tests\n";return 0;
    }catch(const std::exception& e){std::cerr<<"FAIL: "<<e.what()<<"\n";return 1;}
}
