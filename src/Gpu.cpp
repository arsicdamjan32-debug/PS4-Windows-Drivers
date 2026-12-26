#include "../native/ps4_model.h"
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shlwapi.h>
#include <dxgi1_2.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <winternl.h>
#include <d3dkmthk.h>
#include <wrl/client.h>
#include <pdh.h>
#include <pdhmsg.h>
#include <algorithm>
#include <vector>
#include <cmath>
#include <cwchar>
using Microsoft::WRL::ComPtr;
#define API extern "C" __declspec(dllexport)

#include "Display.h"
#include "Frames.h"
#include "../native/ps4gpu_ioctl.h"
API int VerifyStore(const unsigned char *data, unsigned int bytes, unsigned int pci) {
    return Ps4CheckStore(data,bytes,pci);
}

// Never select the default adapter implicitly. Host mode is only for development tests.
static ComPtr<IDXGIAdapter1> findGpu(bool host, DXGI_ADAPTER_DESC1 &desc) {
    ComPtr<IDXGIFactory1> f;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&f)))) return {};
    for (UINT i=0; ; ++i) {
        ComPtr<IDXGIAdapter1> a;
        if (FAILED(f->EnumAdapters1(i,&a))) return {};
        if (FAILED(a->GetDesc1(&desc)) || (desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE)) continue;
        if (host || (desc.VendorId==0x1002 && desc.DeviceId<=0xffff && (desc.DeviceId==0x9924 || Ps4Liverpool((desc.DeviceId<<16)|desc.VendorId)))) return a;
    }
}

struct Monitor {
    std::vector<BYTE> buffer;
    unsigned pci{};
    PDH_HQUERY query{};
    PDH_HCOUNTER busy{},dedicated{};
    int gpuMHz=-1,memMHz=-1,used=-1;
    D3DKMT_HANDLE adapter{};
    wchar_t identifier[80]{};
    ~Monitor(){
        if(query) PdhCloseQuery(query);
        if(adapter){ D3DKMT_CLOSEADAPTER c{adapter}; D3DKMTCloseAdapter(&c); }
    }
};
API Monitor* OpenMonitor(int host) {
    DXGI_ADAPTER_DESC1 desc{};
    if (!findGpu(host!=0,desc)) return nullptr;
    auto m = new(std::nothrow) Monitor();
    if(!m)return nullptr;
    if(!host)m->pci=(desc.DeviceId<<16)|desc.VendorId;
    D3DKMT_OPENADAPTERFROMLUID o{}; o.AdapterLuid=desc.AdapterLuid;
    if(D3DKMTOpenAdapterFromLuid(&o)>=0) m->adapter=o.hAdapter;
    swprintf_s(m->identifier,L"_luid_0x%08x_0x%08x_phys_0_eng_0_engtype_3D",(UINT)o.AdapterLuid.HighPart,o.AdapterLuid.LowPart);
    if(!PdhOpenQueryW(nullptr,0,&m->query)){
        wchar_t path[128];
        swprintf_s(path,L"\\GPU Adapter Memory(luid_0x%08x_0x%08x_phys_0)\\Dedicated Usage",(UINT)o.AdapterLuid.HighPart,o.AdapterLuid.LowPart);
        PdhAddEnglishCounterW(m->query,path,0,&m->dedicated);
        if(!PdhAddEnglishCounterW(m->query,L"\\GPU Engine(*)\\Utilization Percentage",0,&m->busy))
            PdhCollectQueryData(m->query);
    }
    return m;
}
API void CloseMonitor(Monitor* m){ delete m; }
API int ReadSnapshot(Monitor* m,PS4GPU_QUERY* output){
    if(!m || !m->adapter || !m->pci || !output)return 0;
    PS4GPU_QUERY q{};q.Code=IOCTL_PS4GPU_QUERY;q.Version=PS4GPU_ABI;q.Bytes=sizeof(q);
    D3DKMT_ESCAPE e{};e.hAdapter=m->adapter;e.Type=D3DKMT_ESCAPE_DRIVERPRIVATE;
    e.pPrivateDriverData=&q;e.PrivateDriverDataSize=sizeof(q);
    if(D3DKMTEscape(&e)<0 || q.Code!=IOCTL_PS4GPU_QUERY || q.Version!=PS4GPU_ABI ||
       q.Bytes!=sizeof(q) || q.Pci!=m->pci || q.Reserved || !(q.Caps&PS4GPU_PRESENTS))return 0;
    *output=q;return 1;
}
API void ReadExtras(Monitor* m,int* gpu,int* mem,int* vram){
    *gpu=m?m->gpuMHz:-1;*mem=m?m->memMHz:-1;*vram=m?m->used:-1;
}
API void Sample(Monitor* m, int* deciC, int* load){
    *deciC=*load=-1;
    if(!m) return;
    m->gpuMHz=m->memMHz=m->used=-1;
    if(m->adapter){
        D3DKMT_NODE_PERFDATA node{};
        D3DKMT_QUERYADAPTERINFO n{m->adapter,KMTQAITYPE_NODEPERFDATA,&node,sizeof(node)};
        if(D3DKMTQueryAdapterInfo(&n)>=0 && node.Frequency>=1000000 && node.Frequency<=10000000000ull)
            m->gpuMHz=static_cast<int>(node.Frequency/1000000);
        D3DKMT_ADAPTER_PERFDATA data{};
        D3DKMT_QUERYADAPTERINFO q{m->adapter,KMTQAITYPE_ADAPTERPERFDATA,&data,sizeof(data)};
        if(D3DKMTQueryAdapterInfo(&q)>=0){
            if(data.Temperature>0 && data.Temperature<=1500)*deciC=data.Temperature;
            if(data.MemoryFrequency>=1000000 && data.MemoryFrequency<=20000000000ull)
                m->memMHz=static_cast<int>(data.MemoryFrequency/1000000);
        }
    }
    if(!m->query || PdhCollectQueryData(m->query))return;
    PDH_FMT_COUNTERVALUE amount{};
    if(m->dedicated && !PdhGetFormattedCounterValue(m->dedicated,PDH_FMT_LARGE,nullptr,&amount) &&
       amount.CStatus<=PDH_CSTATUS_NEW_DATA && amount.largeValue>=0 && amount.largeValue<(1ll<<48))
        m->used=static_cast<int>(amount.largeValue>>20);
    if(!m->busy)return;
    DWORD size=static_cast<DWORD>(m->buffer.size()),count=0;
    auto items=reinterpret_cast<PDH_FMT_COUNTERVALUE_ITEM_W*>(m->buffer.data());
    auto status=PdhGetFormattedCounterArrayW(m->busy,PDH_FMT_DOUBLE,&size,&count,items);
    if(status==PDH_MORE_DATA){
        if(!size || size>16777216)return;
        try{m->buffer.resize(size);}catch(...){return;}
        items=reinterpret_cast<PDH_FMT_COUNTERVALUE_ITEM_W*>(m->buffer.data());
        status=PdhGetFormattedCounterArrayW(m->busy,PDH_FMT_DOUBLE,&size,&count,items);
    }
    if(status || count>m->buffer.size()/sizeof(*items))return;
    bool found=false;
    double sum=0;
    for(DWORD i=0;i<count;i++) {
        auto &v=items[i].FmtValue;
        if(v.CStatus>PDH_CSTATUS_NEW_DATA || !std::isfinite(v.doubleValue)) continue;
        if(StrStrIW(items[i].szName,m->identifier)) {sum+=v.doubleValue;found=true;}
    }
    if(found) *load=(int)std::clamp(sum+0.5,0.0,100.0);
}

// Draw a full-screen triangle and verify two distinct shader outputs through a staging resource.
// Verification excludes the software router and an explicit WARP adapter.
#define TRY(call) do { HRESULT hr=(call); if(FAILED(hr)) { swprintf_s(msg,512,L"%hs failed (0x%08X)",#call,(UINT)hr); return 0; } } while(0)
API int DrawTest(int host, wchar_t* msg){
    DXGI_ADAPTER_DESC1 desc{};
    auto a=findGpu(host!=0,desc);
    if(!a){wcscpy_s(msg,512,L"No matching DXGI hardware adapter.");return 0;}
    D3D_FEATURE_LEVEL fl=D3D_FEATURE_LEVEL_11_0;
    ComPtr<ID3D11Device> d; ComPtr<ID3D11DeviceContext> c;
    TRY(D3D11CreateDevice(a.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,0,&fl,1,D3D11_SDK_VERSION,&d,nullptr,&c));
    if(!host && (!GetModuleHandleW(L"amdgpu_wddm_dxvk.dll") || !GetModuleHandleW(L"amdgpu_wddm_radv_d3d11.dll") || GetModuleHandleW(L"bc250d3d.dll"))){
        wcscpy_s(msg,512,L"The PS4 DXVK + RADV route could not be confirmed. Check stage 8 and CPU overrides.");return 0;
    }
    const char shader[]=R"(
    float4 vs(uint id:SV_VertexID):SV_POSITION {
        return float4(id==1?3:-1, id==2?-3:1, 0, 1);
    }
    float4 ps(float4 p:SV_POSITION):SV_TARGET {
        return float4(p.x/1280.0,p.y/720.0,0.5,1.0);
    }
    float4 tiles(float4 p:SV_POSITION):SV_TARGET {
        uint x=(uint)p.x, y=(uint)p.y;
        uint high=(x>>8) | ((y>>8)<<3);
        return float4(x & 255, y & 255, high ^ 165, 255) / 255.0;
    })";
    ComPtr<ID3DBlob> v,p,pattern;
    TRY(D3DCompile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"vs","vs_5_0",0,0,&v,nullptr));
    TRY(D3DCompile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"ps","ps_5_0",0,0,&p,nullptr));
    TRY(D3DCompile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"tiles","ps_5_0",0,0,&pattern,nullptr));
    ComPtr<ID3D11VertexShader> vs; ComPtr<ID3D11PixelShader> ps,tiles;
    TRY(d->CreateVertexShader(v->GetBufferPointer(),v->GetBufferSize(),nullptr,&vs));
    TRY(d->CreatePixelShader(p->GetBufferPointer(),p->GetBufferSize(),nullptr,&ps));
    TRY(d->CreatePixelShader(pattern->GetBufferPointer(),pattern->GetBufferSize(),nullptr,&tiles));
    D3D11_TEXTURE2D_DESC td{1280,720,1,1,DXGI_FORMAT_R8G8B8A8_UNORM,{1,0},D3D11_USAGE_DEFAULT,D3D11_BIND_RENDER_TARGET,0,0};
    ComPtr<ID3D11Texture2D> rt,read;
    TRY(d->CreateTexture2D(&td,nullptr,&rt));
    td.Usage=D3D11_USAGE_STAGING;td.BindFlags=0;td.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
    TRY(d->CreateTexture2D(&td,nullptr,&read));
    ComPtr<ID3D11RenderTargetView> view;
    TRY(d->CreateRenderTargetView(rt.Get(),nullptr,&view));
    D3D11_VIEWPORT vp{0,0,1280,720,0,1};
    c->RSSetViewports(1,&vp);
    c->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    c->VSSetShader(vs.Get(),nullptr,0);
    // Render twice to the same surface. The second shader encodes every pixel's
    // coordinates so a stale tile or a one-pixel offset cannot hide in a gradient.
    for(unsigned pass=0;pass<2;++pass){
        c->OMSetRenderTargets(1,view.GetAddressOf(),nullptr);
        c->PSSetShader(pass?tiles.Get():ps.Get(),nullptr,0);
        c->Draw(3,0); c->OMSetRenderTargets(0,nullptr,nullptr);
        c->CopyResource(read.Get(),rt.Get());
        D3D11_MAPPED_SUBRESOURCE map{};
        TRY(c->Map(read.Get(),0,D3D11_MAP_READ,0,&map));
        bool ok=map.pData && map.RowPitch>=1280*4;
        if(!ok)wcscpy_s(msg,512,L"Invalid D3D11 readback pitch.");
        for(unsigned y=0;ok && y<720;++y){
            const BYTE* row=static_cast<const BYTE*>(map.pData)+size_t(y)*map.RowPitch;
            for(unsigned x=0;x<1280;++x){
                const BYTE* px=row+x*4;
                int r=pass?int(x&255):int(((2*x+1)*255+1280)/2560);
                int g=pass?int(y&255):int(((2*y+1)*255+720)/1440);
                int b=pass?int(((x>>8)|((y>>8)<<3))^165):128;
                int tolerance=pass?0:1;
                if(abs(px[0]-r)>tolerance || abs(px[1]-g)>tolerance || abs(px[2]-b)>tolerance || px[3]!=255){
                    swprintf_s(msg,512,L"D3D11 pass %u mismatch at (%u,%u), expected %d,%d,%d,255, read %u,%u,%u,%u",
                               pass+1,x,y,r,g,b,(unsigned)px[0],(unsigned)px[1],(unsigned)px[2],(unsigned)px[3]);
                    ok=false;break;
                }
            }
        }
        c->Unmap(read.Get(),0);
        if(!ok)return 0;
    }
    swprintf_s(msg,512,L"%s  /  %s  /  720p shader readback passed (2 frames, 1843200 pixels)",
               desc.Description,host?L"Host D3D11":L"D3D11 via DXVK + RADV");
    return 1;
}
