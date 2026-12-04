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
    Bytes draw(ID3D11Buffer* vb,ID3D11Buffer* ib,bool half,bool readPixels=true){
        UINT stride=half?16:20,offset=0;
        D3D11_INPUT_ELEMENT_DESC elements[]={{"POSITION",0,half?DXGI_FORMAT_R16G16B16A16_FLOAT:DXGI_FORMAT_R32G32B32_FLOAT,0,0,D3D11_INPUT_PER_VERTEX_DATA,0},{"COLOR",0,DXGI_FORMAT_R8G8B8A8_UNORM,0,half?8u:12u,D3D11_INPUT_PER_VERTEX_DATA,0}};
        ComPtr<ID3D11InputLayout> layout;check(device->CreateInputLayout(elements,2,vsCode->GetBufferPointer(),vsCode->GetBufferSize(),&layout),"input layout");
        ctx->IASetInputLayout(layout.Get());ctx->IASetVertexBuffers(0,1,&vb,&stride,&offset);ctx->IASetIndexBuffer(ib,DXGI_FORMAT_R16_UINT,0);ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        ctx->VSSetShader(vs.Get(),nullptr,0);ctx->PSSetShader(ps.Get(),nullptr,0);ctx->RSSetState(raster.Get());
        D3D11_VIEWPORT vp{0,0,float(W),float(H),0,1};ctx->RSSetViewports(1,&vp);
        auto view=rtv.Get();ctx->OMSetRenderTargets(1,&view,nullptr);const float bg[]={.07f,.08f,.10f,1};ctx->ClearRenderTargetView(view,bg);
        ctx->DrawIndexed(6,0,0); // cloth quad
        ctx->DrawIndexed(12,6,4); // two body quads, mesh-local indices + base vertex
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

LRESULT CALLBACK windowProc(HWND hwnd,UINT msg,WPARAM wp,LPARAM lp){
    if(msg==WM_CLOSE||(msg==WM_KEYDOWN&&wp==VK_ESCAPE)){DestroyWindow(hwnd);return 0;}
    if(msg==WM_DESTROY){PostQuitMessage(0);return 0;}
    return DefWindowProcW(hwnd,msg,wp,lp);
}
void captureLab(bool half,bool warp){
    const auto inst=GetModuleHandleW(nullptr);
    WNDCLASSW wc{};wc.lpfnWndProc=windowProc;wc.hInstance=inst;wc.hCursor=LoadCursorW(nullptr,MAKEINTRESOURCEW(32512));wc.lpszClassName=L"XIVClothCaptureLab";
    require(RegisterClassW(&wc)!=0,"register window");
    constexpr DWORD style=WS_OVERLAPPED|WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX;
    RECT rect{0,0,LONG(W),LONG(H)};require(AdjustWindowRect(&rect,style,FALSE)!=0,"window rect");
    auto hwnd=CreateWindowExW(0,wc.lpszClassName,half?L"DX11 Capture Lab - Half4 (F12 capture, Esc exit)":L"DX11 Capture Lab - Float3 (F12 capture, Esc exit)",style,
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
    auto vb=lab.buffer(vertices,D3D11_BIND_VERTEX_BUFFER,D3D11_USAGE_IMMUTABLE);
    auto ib=lab.buffer(indices,D3D11_BIND_INDEX_BUFFER,D3D11_USAGE_IMMUTABLE);
    ShowWindow(hwnd,SW_SHOW);
    std::cout<<"Capture lab: "<<(half?"half4":"float3")<<"; two indexed draws per frame; close window or Esc to exit.\n";
    bool running=true;while(running){
        MSG msg{};while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){
            if(msg.message==WM_QUIT){running=false;break;}TranslateMessage(&msg);DispatchMessageW(&msg);
        }
        if(!running)break;
        if(IsIconic(hwnd)){Sleep(50);continue;}
        lab.draw(vb.Get(),ib.Get(),half,false);
        lab.ctx->CopyResource(back.Get(),lab.target.Get());
        check(swap->Present(1,0),"present");
        Sleep(10);
    }
    lab.ctx->ClearState();lab.ctx->Flush();
}

int main(int argc,char** argv){
    try{bool warp=false;std::string captureMode;std::filesystem::path out="capture";for(int i=1;i<argc;i++){std::string a=argv[i];if(a=="--warp")warp=true;else if(a=="--capture-lab"&&i+1<argc)captureMode=argv[++i];else if(a=="--out"&&i+1<argc)out=argv[++i];else throw std::runtime_error("Usage: dx11-lab [--warp] [--out directory] [--capture-lab float3|half4]");}
        if(!captureMode.empty()){require(captureMode=="float3"||captureMode=="half4","invalid capture format");captureLab(captureMode=="half4",warp);return 0;}
        std::filesystem::create_directories(out);Lab lab(warp);run(lab,false,out);run(lab,true,out);std::cout<<"PASS all isolated DX11 tests\n";return 0;
    }catch(const std::exception& e){std::cerr<<"FAIL: "<<e.what()<<"\n";return 1;}
}
