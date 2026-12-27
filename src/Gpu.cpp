#include "../native/ps4_model.h"
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shlwapi.h>
#include <dxgi1_4.h>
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
#include "Telemetry.h"
API int VerifyStore(const unsigned char *data, unsigned int bytes, unsigned int pci) {
    return Ps4CheckStore(data,bytes,pci);
}

namespace {
bool ps4Id(UINT vendor,UINT device){
    return vendor==0x1002 && device<=0xffff && (device==0x9924 || Ps4Liverpool((device<<16)|vendor));
}
bool sameLuid(LUID a,LUID b){return a.LowPart==b.LowPart && a.HighPart==b.HighPart;}
bool softwareAdapter(const DXGI_ADAPTER_DESC1& d){
    // The display-attached Microsoft Basic Render Driver can omit the software flag.
    return (d.Flags&DXGI_ADAPTER_FLAG_SOFTWARE) || (d.VendorId==0x1414 && d.DeviceId==0x008C);
}
bool localHardware(const DXGI_ADAPTER_DESC1& d){
    return !softwareAdapter(d) && !(d.Flags&DXGI_ADAPTER_FLAG_REMOTE);
}
template<class T> NTSTATUS kmtQuery(D3DKMT_HANDLE handle,KMTQUERYADAPTERINFOTYPE type,T& data){
    D3DKMT_QUERYADAPTERINFO q{handle,type,&data,sizeof(data)};
    return D3DKMTQueryAdapterInfo(&q);
}

// DXGI can expose only the software renderer while a display-only miniport
// owns the PS4 output. Keep that adapter's telemetry separate from rendering.
struct DxSelection {
    ComPtr<IDXGIAdapter1> render;
    LUID luid{};
    UINT pci{};
    bool softwareOnly{};
    wchar_t listing[192]{},error[72]{},kernel[96]{};

    void list(const wchar_t* item){
        size_t used=wcslen(listing);
        _snwprintf_s(listing+used,_countof(listing)-used,_TRUNCATE,L"%s%s",used?L", ":L"",item);
    }
    // EnumAdapters2 returns owned handles even on unrelated adapters. Only
    // carry the PCI identity and LUID forward. The monitor opens its own handle.
    void kernelLookup(IDXGIFactory1* factory){
        D3DKMT_ADAPTERINFO entries[32]{};
        D3DKMT_ENUMADAPTERS2 all{_countof(entries),entries};
        NTSTATUS status=D3DKMTEnumAdapters2(&all);
        if(status<0){swprintf_s(kernel,L"KMT enumeration failed 0x%08X",UINT(status));return;}
        NTSTATUS idError=0;
        UINT matches=0;
        bool renderable=false;
        for(ULONG i=0;i<std::min<ULONG>(all.NumAdapters,_countof(entries));i++){
            auto& entry=entries[i];
            D3DKMT_QUERY_DEVICE_IDS ids{};
            NTSTATUS query=kmtQuery(entry.hAdapter,KMTQAITYPE_PHYSICALADAPTERDEVICEIDS,ids);
            if(query<0)idError=query;
            else if(ps4Id(ids.DeviceIds.VendorID,ids.DeviceIds.DeviceID)){
                D3DKMT_ADAPTERTYPE type{};
                NTSTATUS typed=kmtQuery(entry.hAdapter,KMTQAITYPE_ADAPTERTYPE,type);
                if(typed<0 || !type.SoftwareDevice){
                    ++matches;
                    luid=entry.AdapterLuid;
                    pci=(ids.DeviceIds.DeviceID<<16)|ids.DeviceIds.VendorID;
                    renderable=typed>=0 && type.RenderSupported;
                }
            }
            D3DKMT_CLOSEADAPTER close{entry.hAdapter};D3DKMTCloseAdapter(&close);
        }
        if(matches!=1){
            pci=0;
            if(matches)wcscpy_s(kernel,L"Multiple PS4 KMT adapters. Check Device Manager");
            else if(idError<0)swprintf_s(kernel,L"KMT physical ID query failed 0x%08X",UINT(idError));
            else swprintf_s(kernel,L"No PS4 PCI match in %lu KMT adapters",all.NumAdapters);
            return;
        }
        if(!factory || !renderable)return;
        // Retry via the actual kernel LUID. Do not adopt the default adapter,
        // Microsoft Basic Render Driver, a mismatched PCI ID, or a remote device.
        ComPtr<IDXGIFactory4> f4;
        ComPtr<IDXGIAdapter1> candidate;
        DXGI_ADAPTER_DESC1 d{};
        HRESULT hr=factory->QueryInterface(IID_PPV_ARGS(&f4));
        if(SUCCEEDED(hr))hr=f4->EnumAdapterByLuid(luid,IID_PPV_ARGS(&candidate));
        if(SUCCEEDED(hr))hr=candidate->GetDesc1(&d);
        if(FAILED(hr))swprintf_s(kernel,L"DXGI LUID lookup failed 0x%08X",UINT(hr));
        else if(sameLuid(d.AdapterLuid,luid) && localHardware(d) && d.VendorId==(pci&0xffff) && d.DeviceId==(pci>>16)){
            render=candidate;
            wcscpy_s(kernel,L"Matched by KMT LUID");
        }else wcscpy_s(kernel,L"DXGI LUID returned an incompatible adapter");
    }
    explicit DxSelection(bool host){
        ComPtr<IDXGIFactory1> factory;
        bool allSoftware=true;
        HRESULT hr=CreateDXGIFactory1(IID_PPV_ARGS(&factory));
        if(FAILED(hr))swprintf_s(error,L"CreateDXGIFactory1 failed 0x%08X",UINT(hr));
        else for(UINT i=0;i<64;i++){
            ComPtr<IDXGIAdapter1> a;
            hr=factory->EnumAdapters1(i,&a);
            if(hr==DXGI_ERROR_NOT_FOUND){softwareOnly=i>0 && allSoftware;break;}
            if(FAILED(hr)){swprintf_s(error,L"EnumAdapters1[%u] failed 0x%08X",i,UINT(hr));break;}
            DXGI_ADAPTER_DESC1 d{};
            wchar_t item[96]{};
            hr=a->GetDesc1(&d);
            if(FAILED(hr)){
                allSoftware=false;
                swprintf_s(item,L"GetDesc1[%u] failed 0x%08X",i,UINT(hr));list(item);continue;
            }
            const bool software=softwareAdapter(d);
            if(!software)allSoftware=false;
            swprintf_s(item,L"%04X:%04X %.36s%s",d.VendorId,d.DeviceId,d.Description,
                       software?L" (software)":d.Flags&DXGI_ADAPTER_FLAG_REMOTE?L" (remote)":L"");
            list(item);
            if(!render && localHardware(d) && (host || ps4Id(d.VendorId,d.DeviceId))){
                render=a;luid=d.AdapterLuid;
                if(!host)pci=(d.DeviceId<<16)|d.VendorId;
            }
        }
        if(!render && !host)kernelLookup(factory.Get());
    }
};
}

struct Monitor {
    std::vector<BYTE> buffer;
    unsigned pci{},telemetryVersion{};
    PDH_HQUERY query{};
    PDH_HCOUNTER busy{},dedicated{};
    int gpuMHz=-1,memMHz=-1,used=-1,rpm=-1;
    D3DKMT_HANDLE adapter{};
    wchar_t identifier[80]{};
    ~Monitor(){
        if(query) PdhCloseQuery(query);
        if(adapter){ D3DKMT_CLOSEADAPTER c{adapter}; D3DKMTCloseAdapter(&c); }
    }
};
API Monitor* OpenMonitor(int host) {
    DxSelection selected(host!=0);
    if (!selected.render && !selected.pci) return nullptr;
    auto m = new(std::nothrow) Monitor();
    if(!m)return nullptr;
    m->pci=selected.pci;
    D3DKMT_OPENADAPTERFROMLUID o{}; o.AdapterLuid=selected.luid;
    if(D3DKMTOpenAdapterFromLuid(&o)>=0) m->adapter=o.hAdapter;
    if(!selected.render){
        if(!m->adapter){delete m;return nullptr;}
        return m; // KMT-only display. Never attribute software PDH counters to the GPU.
    }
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
static int readSnapshot(Monitor* m,PS4GPU_QUERY* output,NTSTATUS* status){
    if(!m || !m->adapter || !m->pci || !output)return 0;
    PS4GPU_QUERY q{};q.Code=IOCTL_PS4GPU_QUERY;q.Version=PS4GPU_ABI;q.Bytes=sizeof(q);
    D3DKMT_ESCAPE e{};e.hAdapter=m->adapter;e.Type=D3DKMT_ESCAPE_DRIVERPRIVATE;
    e.pPrivateDriverData=&q;e.PrivateDriverDataSize=sizeof(q);
    *status=D3DKMTEscape(&e);
    if(*status<0 || q.Code!=IOCTL_PS4GPU_QUERY || q.Version!=PS4GPU_ABI ||
       q.Bytes!=sizeof(q) || q.Pci!=m->pci || q.Reserved || !(q.Caps&PS4GPU_PRESENTS))return 0;
    *output=q;return 1;
}
API int FanRpm(Monitor* m){return m?m->rpm:-1;}
API int ReadSnapshot(Monitor* m,PS4GPU_QUERY* output){
    NTSTATUS status{};return readSnapshot(m,output,&status);
}
API int ReadDiagnostics(Monitor* m,PS4GPU_DIAGNOSTICS* output,UINT bytes,NTSTATUS* status){
    if(!status)return 0;
    *status=NTSTATUS(0xc000000du);
    if(!output || bytes!=sizeof(*output))return 0;
    *output={};
    if(!m || !m->adapter || !m->pci)return 0;
    return LiverpoolTelemetry::query(m->adapter,m->pci,m->telemetryVersion,*output,*status);
}
API void ReadExtras(Monitor* m,int* gpu,int* mem,int* vram){
    *gpu=m?m->gpuMHz:-1;*mem=m?m->memMHz:-1;*vram=m?m->used:-1;
}
// The game and adapter use one PDH sample at the same timestamp. Match a
// whole PID and a whole engine identifier so PID 42 never counts PID 420.
static int engineOwner(const wchar_t* name,const wchar_t* engine,UINT pid){
    if(!name || !engine || !*engine || _wcsnicmp(name,L"pid_",4)!=0)return 0;
    auto p=name+4;
    if(*p<L'0' || *p>L'9')return 0;
    UINT owner=0;
    while(*p>=L'0' && *p<=L'9'){
        UINT digit=UINT(*p++-L'0');
        if(owner>(UINT_MAX-digit)/10u)return 0;
        owner=owner*10u+digit;
    }
    if(_wcsicmp(p,engine)!=0)return 0;
    return pid && owner==pid?2:1;
}
API int CheckEngineCounters(){
    const auto id=L"_luid_0x00000000_0x00001234_phys_0_eng_0_engtype_3D";
    return engineOwner(L"pid_42_luid_0x00000000_0x00001234_phys_0_eng_0_engtype_3D",id,42)==2 &&
           engineOwner(L"pid_420_luid_0x00000000_0x00001234_phys_0_eng_0_engtype_3D",id,42)==1 &&
           !engineOwner(L"pid_42_luid_0x00000000_0x00001235_phys_0_eng_0_engtype_3D",id,42) &&
           !engineOwner(L"pid_42_luid_0x00000000_0x00001234_phys_0_eng_0_engtype_3D_extra",id,42) &&
           !engineOwner(L"pid_4294967338_luid_0x00000000_0x00001234_phys_0_eng_0_engtype_3D",id,42);
}
API void SampleGame(Monitor* m,UINT pid,int* game,int* deciC,int* load){
    *game=*deciC=*load=-1;
    if(!m) return;
    m->gpuMHz=m->memMHz=m->used=m->rpm=-1;
    if(m->adapter){
        D3DKMT_NODE_PERFDATA node{};
        D3DKMT_QUERYADAPTERINFO n{m->adapter,KMTQAITYPE_NODEPERFDATA,&node,sizeof(node)};
        if(D3DKMTQueryAdapterInfo(&n)>=0 && node.Frequency>=1000000 && node.Frequency<=10000000000ull)
            m->gpuMHz=static_cast<int>(node.Frequency/1000000);
        D3DKMT_ADAPTER_PERFDATA data{};
        D3DKMT_QUERYADAPTERINFO q{m->adapter,KMTQAITYPE_ADAPTERPERFDATA,&data,sizeof(data)};
        if(D3DKMTQueryAdapterInfo(&q)>=0){
            if(data.FanRPM>0 && data.FanRPM<=INT_MAX)m->rpm=static_cast<int>(data.FanRPM);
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
    bool found=false,child=false;
    double sum=0,usage=0;
    for(DWORD i=0;i<count;i++) {
        auto &v=items[i].FmtValue;
        if(v.CStatus>PDH_CSTATUS_NEW_DATA || !std::isfinite(v.doubleValue)) continue;
        if(v.doubleValue<0)continue;
        const int match=engineOwner(items[i].szName,m->identifier,pid);
        if(match){sum+=v.doubleValue;found=true;}
        if(match==2){usage+=v.doubleValue;child=true;}
    }
    if(found) *load=(int)std::clamp(sum+0.5,0.0,100.0);
    if(child) *game=(int)std::clamp(usage+0.5,0.0,100.0);
}
API void Sample(Monitor* m,int* deciC,int* load){
    int ignored;SampleGame(m,0,&ignored,deciC,load);
}

#include "DxProbe.h"

// The WGL dispatcher can select a software pixel format or another adapter.
// Match this particular window to the same live PS4 miniport as the GPU tests.
// Keep the extra entrypoint optional on stripped Windows images.
API UINT GlDeviceId(HDC dc,wchar_t* msg){
    if(!msg || !dc)return 0;
    DxSelection match(false);
    if(!dxStageReady(match,msg,false))return 0;
    DxLibrary gdi(L"gdi32.dll");
    auto open=gdi.entry<decltype(&D3DKMTOpenAdapterFromHdc)>("D3DKMTOpenAdapterFromHdc");
    D3DKMT_OPENADAPTERFROMHDC target{};target.hDc=dc;
    if(!open || open(&target)<0 || !target.hAdapter){
        wcscpy_s(msg,512,L"Cannot confirm the WGL window's display adapter.");return 0;
    }
    D3DKMT_CLOSEADAPTER close{target.hAdapter};D3DKMTCloseAdapter(&close);
    if(!sameLuid(target.AdapterLuid,match.luid)){
        wcscpy_s(msg,512,L"The WGL window is on a different adapter from ps4gpu.");return 0;
    }
    swprintf_s(msg,512,L"PS4 1002:%04X, live WDDM, D0, window adapter matched.",match.pci>>16);
    return match.pci>>16;
}

// The independent loader probe can still report a missing runtime or a failed
// enumeration without a PS4. It must not submit work to an unmatched GPU.
int probeVulkanAdapter(bool host,UINT pci,LUID luid,wchar_t* msg);
API int VulkanTest(int host,wchar_t* msg){
    if(!msg || (host!=0 && host!=1))return 0;
    if(host)return probeVulkanAdapter(true,0,{},msg);
    DxSelection match(false);
    wchar_t state[512]{};
    const bool ready=dxStageReady(match,state,false);
    int ok=probeVulkanAdapter(false,ready?match.pci:0,match.luid,msg);
    if(!ready){
        size_t used=wcslen(msg);
        if(used<511)_snwprintf_s(msg+used,512-used,_TRUNCATE,L" %s",state);
        return 0;
    }
    return ok;
}

// Draw a full-screen triangle and verify two distinct shader outputs through a staging resource.
#define TRY(call) do { HRESULT hr=(call); if(FAILED(hr))return dx.fail(L## #call,hr); } while(0)
API int DrawTest(int host, wchar_t* msg){
    DxProbe dx(msg);
    if(!dx.open(host))return 0;
    auto& d=dx.device; auto& c=dx.context;
    DxLibrary compiler(L"d3dcompiler_47.dll");
    auto compile=compiler.entry<decltype(&D3DCompile)>("D3DCompile");
    if(!compile){
        wcscpy_s(msg,512,L"Shader test requires the Windows d3dcompiler_47.dll. The DXGI present test can run independently.");return 0;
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
    TRY(compile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"vs","vs_5_0",0,0,&v,nullptr));
    TRY(compile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"ps","ps_5_0",0,0,&p,nullptr));
    TRY(compile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"tiles","ps_5_0",0,0,&pattern,nullptr));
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
               dx.desc.Description,dx.route);
    return 1;
}
#undef TRY
