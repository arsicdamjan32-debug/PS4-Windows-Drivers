// SPDX-License-Identifier: MIT
#pragma once
// Standalone D3D11 checks. A missing optional runtime must not prevent the
// control panel from loading its monitor, driver management or recovery UI.
namespace {
struct DxLibrary {
    HMODULE module;
    explicit DxLibrary(const wchar_t* name) : module(LoadLibraryExW(name,nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32)) {}
    DxLibrary(const DxLibrary&)=delete;
    DxLibrary& operator=(const DxLibrary&)=delete;
    ~DxLibrary(){if(module)FreeLibrary(module);}
    template<class T> T entry(const char* name) const {
        return module?reinterpret_cast<T>(reinterpret_cast<void*>(GetProcAddress(module,name))):nullptr;
    }
};

// Keep registration, live miniport state and successful rendering distinct.
// Neither a staged INF nor a registered UMD means Windows started the renderer.
bool dxStageReady(const DxSelection& selected,wchar_t* msg,bool requireDxgi=true){
    const wchar_t* reason=selected.softwareOnly ?
        L"DXGI found only software adapters. PS4 D3D11 needs full WDDM. Check Startup details for Live WDDM Stage 8." :
        L"No PS4 DXGI hardware match. Check the display driver and Stage 8 startup report.";
    if(!requireDxgi)reason=L"No active PS4 rendering adapter. Check Startup details for Live WDDM Stage 8.";
    wchar_t detail[212]{},state[108]{},driver[72]{};
    bool ready=false;
    if(selected.pci){
        D3DKMT_OPENADAPTERFROMLUID o{};o.AdapterLuid=selected.luid;
        Monitor monitor;monitor.pci=selected.pci;
        NTSTATUS status=D3DKMTOpenAdapterFromLuid(&o);
        if(status<0 || !o.hAdapter){
            reason=L"PS4 adapter could not be opened. Refresh and check Device Manager.";
            swprintf_s(detail,L"OpenAdapterFromLuid failed 0x%08X",UINT(status));
        }else{
            monitor.adapter=o.hAdapter;
            D3DKMT_QUERY_DEVICE_IDS ids{};
            if(kmtQuery(o.hAdapter,KMTQAITYPE_PHYSICALADAPTERDEVICEIDS,ids)>=0 &&
               (ids.DeviceIds.VendorID!=(selected.pci&0xffff) || ids.DeviceIds.DeviceID!=(selected.pci>>16))){
                swprintf_s(msg,512,L"PS4 PCI identity changed. Expected 1002:%04X, KMT returned %04X:%04X. Refresh before retrying.",
                           selected.pci>>16,ids.DeviceIds.VendorID,ids.DeviceIds.DeviceID);
                return false;
            }
            D3DKMT_ADAPTERTYPE type{};
            NTSTATUS typed=kmtQuery(o.hAdapter,KMTQAITYPE_ADAPTERTYPE,type);
            D3DKMT_UMDFILENAMEINFO umd{};umd.Version=KMTUMDVERSION_DX11;
            NTSTATUS named=kmtQuery(o.hAdapter,KMTQAITYPE_UMDRIVERNAME,umd);
            umd.UmdFileName[_countof(umd.UmdFileName)-1]=0;
            if(named<0)swprintf_s(driver,L"D3D11 UMD query 0x%08X",UINT(named));
            else swprintf_s(driver,L"D3D11 UMD %.48s",umd.UmdFileName[0]?PathFindFileNameW(umd.UmdFileName):L"unregistered");
            PS4GPU_QUERY q{};
            const bool live=readSnapshot(&monitor,&q,&status)!=0;
            if(!live){
                if(status<0)swprintf_s(state,L"ps4gpu escape 0x%08X",UINT(status));
                else wcscpy_s(state,L"Invalid ps4gpu snapshot");
            }else{
                const wchar_t* power[]={L"power unknown",L"D0",L"D1",L"D2",L"D3"};
                swprintf_s(state,L"%s, %s",q.Caps&PS4GPU_WDDM?L"full WDDM":L"display-only",
                           power[(q.Caps&PS4GPU_POWER) && q.Power<_countof(power)?q.Power:0]);
            }
            if(typed>=0 && type.SoftwareDevice)reason=L"KMT reports a software device. Check the active display driver.";
            else if((live && !(q.Caps&PS4GPU_WDDM)) || (typed>=0 && type.DisplaySupported && !type.RenderSupported))
                reason=L"PS4 display-only path. GPU rendering needs full WDDM. Check the Stage 8 startup report.";
            else if(typed>=0 && !type.RenderSupported)reason=L"Windows reports no rendering support for this PS4 adapter.";
            else if(!live)reason=L"Cannot confirm the PS4 driver. Check the installed version and startup report.";
            else if(!(q.Caps&PS4GPU_POWER) || q.Power!=PowerDeviceD0)reason=L"PS4 D0 power state unconfirmed. Retry after resume.";
            else if(requireDxgi && !selected.render)reason=L"Full WDDM reported but PS4 missing from DXGI. Check D3D11 driver registration.";
            else{reason=requireDxgi?L"PS4 DXGI hardware matched.":L"PS4 rendering adapter matched.";ready=true;}
            if(typed>=0)_snwprintf_s(detail,_countof(detail),_TRUNCATE,L"KMT 1002:%04X render=%u display=%u / %s / %s",
                selected.pci>>16,UINT(type.RenderSupported),UINT(type.DisplaySupported),state,driver);
            else _snwprintf_s(detail,_countof(detail),_TRUNCATE,L"KMT 1002:%04X type query 0x%08X / %s / %s",selected.pci>>16,UINT(typed),state,driver);
        }
    }
    _snwprintf_s(msg,512,_TRUNCATE,L"%s%s%s%s%s%s%s / DXGI [%s]",reason,detail[0]?L" ":L"",detail,
                 selected.error[0]?L" ":L"",selected.error,selected.kernel[0]?L" ":L"",selected.kernel,
                 selected.listing[0]?selected.listing:L"none enumerated");
    return ready;
}

struct DxProbe {
    DxLibrary runtime{L"d3d11.dll"}; // release COM objects before unloading the runtime
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGIAdapter1> adapter;
    DXGI_ADAPTER_DESC1 desc{};
    const wchar_t* route{};
    wchar_t* msg;
    explicit DxProbe(wchar_t* output) : msg(output) {}

    int fail(const wchar_t* step,HRESULT hr) const {
        HRESULT removed=device?device->GetDeviceRemovedReason():S_OK;
        if(FAILED(removed))swprintf_s(msg,512,L"%s / %s failed (0x%08X), device removed (0x%08X)",route,step,UINT(hr),UINT(removed));
        else swprintf_s(msg,512,L"%s / %s failed (0x%08X)",route,step,UINT(hr));
        return 0;
    }
    int open(int host){
        if(!msg)return 0;
        if(host<0 || host>2){wcscpy_s(msg,512,L"Unknown DirectX test mode.");return 0;}
        const bool warp=host==2;
        route=warp?L"D3D11 WARP (software)":host?L"Host D3D11":L"PS4 D3D11";
        auto create=runtime.entry<decltype(&D3D11CreateDevice)>("D3D11CreateDevice");
        if(!create){wcscpy_s(msg,512,L"D3D11CreateDevice is unavailable in the Windows d3d11.dll runtime.");return 0;}
        LUID expected{};
        UINT expectedPci{};
        ComPtr<IDXGIAdapter1> selected;
        if(!warp){
            DxSelection match(host!=0);
            if(!host && !dxStageReady(match,msg))return 0;
            if(!match.render){
                swprintf_s(msg,512,L"No local DXGI hardware adapter. %s DXGI [%s]",match.error,match.listing);return 0;
            }
            selected=match.render;expected=match.luid;expectedPci=match.pci;
        }
        const D3D_FEATURE_LEVEL level=D3D_FEATURE_LEVEL_11_0;
        HRESULT hr=create(selected.Get(),warp?D3D_DRIVER_TYPE_WARP:D3D_DRIVER_TYPE_UNKNOWN,nullptr,
                          0,&level,1,D3D11_SDK_VERSION,&device,nullptr,&context);
        if(FAILED(hr)){
            if(host)return fail(L"D3D11CreateDevice FL11_0",hr);
            wchar_t inventory[512]{};wcscpy_s(inventory,msg);
            _snwprintf_s(msg,512,_TRUNCATE,L"D3D11CreateDevice FL11_0 failed 0x%08X. %s",UINT(hr),inventory);
            return 0;
        }
        ComPtr<IDXGIDevice> dxgi;
        ComPtr<IDXGIAdapter> actual;
        if(FAILED(hr=device.As(&dxgi)) || FAILED(hr=dxgi->GetAdapter(&actual)) ||
           FAILED(hr=actual.As(&adapter)) || FAILED(hr=adapter->GetDesc1(&desc)))return fail(L"DXGI adapter query",hr);
        if((warp && !softwareAdapter(desc)) ||
           (!warp && (!localHardware(desc) || !sameLuid(expected,desc.AdapterLuid))) ||
           (!host && (desc.VendorId!=(expectedPci&0xffff) || desc.DeviceId!=(expectedPci>>16)))){
            wcscpy_s(msg,512,L"D3D11 returned an unexpected adapter or software route.");return 0;
        }
        if(!host){
            const wchar_t* dxvk=sizeof(void*)==8?L"amdgpu_wddm_dxvk.dll":L"amdgpu_wddm_dxvk32.dll";
            const wchar_t* radv=sizeof(void*)==8?L"amdgpu_wddm_radv_d3d11.dll":L"amdgpu_wddm_radv_d3d1132.dll";
            if(!GetModuleHandleW(dxvk) || !GetModuleHandleW(radv) || GetModuleHandleW(L"bc250d3d.dll") || GetModuleHandleW(L"bc250d3d32.dll")){
                wcscpy_s(msg,512,L"The PS4 DXVK + RADV route could not be confirmed. Check stage 8 and CPU overrides.");return 0;
            }
            route=L"D3D11 via DXVK + RADV";
        }
        return 1;
    }
};
}

// Report the adapter inventory even when the PS4 is display-only. A pass
// requires a live, powered PS4 render adapter. Neither condition proves a draw.
API int DxInventory(wchar_t* msg){
    if(!msg)return 0;
    DxSelection match(false);
    return dxStageReady(match,msg)?1:0;
}

// 0 = PS4 only, 1 = development hardware, 2 = explicit software control.
// The caller supplies 512 WCHARs. No automatic fallback can pass as hardware.
API int PresentTest(int host,wchar_t* msg){
    DxProbe dx(msg);
    if(!dx.open(host))return 0;
    constexpr UINT width=320,height=180,frames=12;
    RECT work{};
    if(!SystemParametersInfoW(SPI_GETWORKAREA,0,&work,0))return dx.fail(L"desktop query",HRESULT_FROM_WIN32(GetLastError()));
    struct Window {
        HWND handle;
        ~Window(){if(IsWindow(handle))DestroyWindow(handle);}
    } win{CreateWindowExW(WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW,L"STATIC",L"Liverpool D3D11",WS_POPUP,
        work.left+(work.right-work.left-int(width))/2,work.top+(work.bottom-work.top-int(height))/2,
        width,height,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr)};
    if(!win.handle)return dx.fail(L"create test window",HRESULT_FROM_WIN32(GetLastError()));
    ComPtr<IDXGIFactory2> factory;
    HRESULT hr=dx.adapter->GetParent(IID_PPV_ARGS(&factory));
    if(FAILED(hr))return dx.fail(L"DXGI factory",hr);
    DXGI_SWAP_CHAIN_DESC1 config{};
    config.Width=width;config.Height=height;config.Format=DXGI_FORMAT_B8G8R8A8_UNORM;
    config.SampleDesc.Count=1;config.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;
    config.BufferCount=2;config.SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD;
    ComPtr<IDXGISwapChain1> swap;
    hr=factory->CreateSwapChainForHwnd(dx.device.Get(),win.handle,&config,nullptr,nullptr,&swap);
    if(FAILED(hr))return dx.fail(L"CreateSwapChainForHwnd (flip discard)",hr);
    ComPtr<ID3D11Texture2D> back;
    ComPtr<ID3D11RenderTargetView> view;
    if(FAILED(hr=swap->GetBuffer(0,IID_PPV_ARGS(&back))) || FAILED(hr=dx.device->CreateRenderTargetView(back.Get(),nullptr,&view)))
        return dx.fail(L"DXGI back buffer",hr);
    ShowWindow(win.handle,SW_SHOWNOACTIVATE);
    UINT first=0,last=0;
    for(UINT i=0;i<frames;++i){
        MSG event{};
        while(PeekMessageW(&event,win.handle,0,0,PM_REMOVE)){
            if(event.message==WM_QUIT){PostQuitMessage(int(event.wParam));return dx.fail(L"window closed",E_ABORT);}
            DispatchMessageW(&event);
        }
        if(!IsWindowVisible(win.handle) || IsIconic(win.handle))return dx.fail(L"window hidden",E_ABORT);
        const float color[]={0.18f+0.025f*i,0.04f,0.10f,1.0f};
        dx.context->ClearRenderTargetView(view.Get(),color);
        hr=swap->Present(1,0);
        // A positive DXGI status such as OCCLUDED is not a successful frame.
        if(hr!=S_OK)return dx.fail(L"Present(1,0)",hr);
        if(i==0 || i==frames-1){
            hr=swap->GetLastPresentCount(i?&last:&first);
            if(FAILED(hr))return dx.fail(L"GetLastPresentCount",hr);
        }
    }
    if(last-first!=frames-1)return dx.fail(L"DXGI present count did not advance as expected",E_FAIL);
    hr=dx.device->GetDeviceRemovedReason();
    if(FAILED(hr))return dx.fail(L"device status after present",hr);
    // Accepted presents are a queue diagnostic, not physical HDMI refreshes.
    swprintf_s(msg,512,L"%s  /  %s  /  DXGI windowed flip accepted %u presents (sync 1)",dx.desc.Description,dx.route,frames);
    return 1;
}
