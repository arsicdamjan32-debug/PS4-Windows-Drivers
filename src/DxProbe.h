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

// Match the driver snapshot to this DXGI LUID, independent of the dashboard's
// selected adapter or potentially stale registry values from a previous boot.
bool dxStageReady(const DXGI_ADAPTER_DESC1& desc,wchar_t* msg){
    D3DKMT_OPENADAPTERFROMLUID o{};o.AdapterLuid=desc.AdapterLuid;
    Monitor monitor;
    monitor.pci=(desc.DeviceId<<16)|desc.VendorId;
    if(D3DKMTOpenAdapterFromLuid(&o)>=0)monitor.adapter=o.hAdapter;
    PS4GPU_QUERY snapshot{};
    if(!ReadSnapshot(&monitor,&snapshot)){
        wcscpy_s(msg,512,L"Could not read the live ps4gpu driver status. Verify the installed driver and Stage 8 startup report.");return false;
    }
    if(!(snapshot.Caps&PS4GPU_WDDM)){
        wcscpy_s(msg,512,L"PS4 display-only driver active. D3D11 hardware requires full WDDM at Stage 8.");return false;
    }
    if(!(snapshot.Caps&PS4GPU_POWER) || snapshot.Power!=PowerDeviceD0){
        wcscpy_s(msg,512,L"The PS4 adapter is not confirmed in D0. Retry after resume.");return false;
    }
    return true;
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
        DXGI_ADAPTER_DESC1 expected{};
        ComPtr<IDXGIAdapter1> selected;
        if(!warp){
            selected=findGpu(host!=0,expected);
            if(!selected){wcscpy_s(msg,512,L"No matching DXGI hardware adapter.");return 0;}
            if(!host && !dxStageReady(expected,msg))return 0;
        }
        const D3D_FEATURE_LEVEL level=D3D_FEATURE_LEVEL_11_0;
        HRESULT hr=create(selected.Get(),warp?D3D_DRIVER_TYPE_WARP:D3D_DRIVER_TYPE_UNKNOWN,nullptr,
                          0,&level,1,D3D11_SDK_VERSION,&device,nullptr,&context);
        if(FAILED(hr))return fail(L"D3D11CreateDevice FL11_0",hr);
        ComPtr<IDXGIDevice> dxgi;
        ComPtr<IDXGIAdapter> actual;
        if(FAILED(hr=device.As(&dxgi)) || FAILED(hr=dxgi->GetAdapter(&actual)) ||
           FAILED(hr=actual.As(&adapter)) || FAILED(hr=adapter->GetDesc1(&desc)))return fail(L"DXGI adapter query",hr);
        if(bool(desc.Flags&DXGI_ADAPTER_FLAG_SOFTWARE)!=warp ||
           (!warp && (expected.AdapterLuid.LowPart!=desc.AdapterLuid.LowPart || expected.AdapterLuid.HighPart!=desc.AdapterLuid.HighPart))){
            wcscpy_s(msg,512,L"D3D11 returned an unexpected adapter or software route.");return 0;
        }
        if(!host){
            if(!GetModuleHandleW(L"amdgpu_wddm_dxvk.dll") || !GetModuleHandleW(L"amdgpu_wddm_radv_d3d11.dll") || GetModuleHandleW(L"bc250d3d.dll")){
                wcscpy_s(msg,512,L"The PS4 DXVK + RADV route could not be confirmed. Check stage 8 and CPU overrides.");return 0;
            }
            route=L"D3D11 via DXVK + RADV";
        }
        return 1;
    }
};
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
