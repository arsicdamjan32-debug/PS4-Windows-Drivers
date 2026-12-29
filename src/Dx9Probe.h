// SPDX-License-Identifier: MIT
#pragma once
#include <d3d9.h>
#include "Dx9Pixels.h"

// The system Direct3D 9 runtime chooses its installed user-mode driver.
// Never register a wrapper or turn a D3D11/WARP pass into D3D9 evidence.
// Microsoft documentation for GetAdapterLUID, CreateDeviceEx,
// DrawPrimitiveUP and GetRenderTargetData describes this API sequence.
namespace {
struct Dx9Window {
    HWND handle{};
    ~Dx9Window(){if(IsWindow(handle))DestroyWindow(handle);}
};
}

// 0 = matching, live PS4 hardware only. 1 = explicitly selected host hardware.
// The caller supplies 512 WCHARs. This runs in the bounded probe child.
API int Dx9Test(int host,wchar_t* msg){
    using namespace LiverpoolDx9;
    if(!msg)return 0;
    if(host<0 || host>1){wcscpy_s(msg,512,L"Unknown Direct3D 9 test mode.");return 0;}
    const wchar_t* route=host?L"Host D3D9 HAL":L"PS4 D3D9 HAL";
    auto fail=[&](const wchar_t* step,HRESULT status){
        swprintf_s(msg,512,L"%s / %s failed (0x%08X)",route,step,UINT(status));return 0;
    };
    DxSelection selected(host!=0);
    if(!host && !dxStageReady(selected,msg,false))return 0;
    if(host && !selected.render)return fail(L"no local DXGI hardware adapter",DXGI_ERROR_NOT_FOUND);
    DXGI_ADAPTER_DESC1 target{};
    if(selected.render && FAILED(selected.render->GetDesc1(&target)))return fail(L"DXGI adapter description",E_FAIL);
    const UINT expectedPci=host?((target.DeviceId<<16)|target.VendorId):selected.pci;
    RECT work{};
    if(!SystemParametersInfoW(SPI_GETWORKAREA,0,&work,0))return fail(L"desktop query",HRESULT_FROM_WIN32(GetLastError()));
    Dx9Window window;
    window.handle=CreateWindowExW(WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW,L"STATIC",L"Liverpool D3D9",WS_POPUP,
        work.left+(work.right-work.left-int(Width))/2,work.top+(work.bottom-work.top-int(Height))/2,
        Width,Height,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    if(!window.handle)return fail(L"create test window",HRESULT_FROM_WIN32(GetLastError()));
    // Runtime lifetime encloses all Direct3D interfaces. Load only System32,
    // which resolves to the corresponding Windows runtime in the x86 child.
    DxLibrary runtime(L"d3d9.dll");
    if(!runtime.module)return fail(L"load Windows d3d9.dll",HRESULT_FROM_WIN32(GetLastError()));
    using Create9Ex=HRESULT(WINAPI*)(UINT,IDirect3D9Ex**);
    auto create=runtime.entry<Create9Ex>("Direct3DCreate9Ex");
    if(!create)return fail(L"Direct3DCreate9Ex unavailable",E_NOINTERFACE);
    ComPtr<IDirect3D9Ex> d3d;
    HRESULT hr=create(D3D_SDK_VERSION,&d3d);
    if(FAILED(hr) || !d3d)return fail(L"Direct3DCreate9Ex",FAILED(hr)?hr:E_FAIL);
    UINT ordinal=UINT_MAX,matches=0;
    D3DADAPTER_IDENTIFIER9 identity{};
    for(UINT i=0;i<std::min<UINT>(d3d->GetAdapterCount(),64u);i++){
        LUID luid{};D3DADAPTER_IDENTIFIER9 item{};
        if(FAILED(d3d->GetAdapterLUID(i,&luid)) || FAILED(d3d->GetAdapterIdentifier(i,0,&item)))continue;
        if(sameLuid(luid,selected.luid) && item.VendorId==(expectedPci&0xffff) && item.DeviceId==(expectedPci>>16)){
            ordinal=i;identity=item;matches++;
        }
    }
    if(matches!=1)return fail(L"D3D9 adapter LUID and PCI match unavailable",D3DERR_NOTAVAILABLE);
    D3DPRESENT_PARAMETERS parameters{};
    parameters.BackBufferWidth=Width;parameters.BackBufferHeight=Height;
    parameters.BackBufferFormat=D3DFMT_X8R8G8B8;parameters.BackBufferCount=1;
    parameters.MultiSampleType=D3DMULTISAMPLE_NONE;parameters.SwapEffect=D3DSWAPEFFECT_DISCARD;
    parameters.hDeviceWindow=window.handle;parameters.Windowed=TRUE;
    parameters.PresentationInterval=D3DPRESENT_INTERVAL_ONE;
    ComPtr<IDirect3DDevice9Ex> device;
    hr=d3d->CreateDeviceEx(ordinal,D3DDEVTYPE_HAL,window.handle,
        D3DCREATE_HARDWARE_VERTEXPROCESSING|D3DCREATE_FPU_PRESERVE,&parameters,nullptr,&device);
    if(FAILED(hr) || !device)return fail(L"CreateDeviceEx HAL (installed D3D9 route)",FAILED(hr)?hr:E_FAIL);
    D3DDEVICE_CREATION_PARAMETERS creation{};D3DCAPS9 caps{};
    if(FAILED(hr=device->GetCreationParameters(&creation)) || FAILED(hr=device->GetDeviceCaps(&caps)))return fail(L"device identity",hr);
    if(creation.AdapterOrdinal!=ordinal || creation.DeviceType!=D3DDEVTYPE_HAL || caps.DeviceType!=D3DDEVTYPE_HAL ||
       !(creation.BehaviorFlags&D3DCREATE_HARDWARE_VERTEXPROCESSING) ||
       !(caps.DevCaps&D3DDEVCAPS_HWRASTERIZATION))return fail(L"hardware HAL identity changed",E_FAIL);
    if(!host && (GetModuleHandleW(L"bc250d3d.dll") || GetModuleHandleW(L"bc250d3d32.dll")))
        return fail(L"CPU comparison driver loaded",E_FAIL);
    if(FAILED(hr=device->SetFVF(D3DFVF_XYZRHW|D3DFVF_DIFFUSE)) ||
       FAILED(hr=device->SetRenderState(D3DRS_LIGHTING,FALSE)) ||
       FAILED(hr=device->SetRenderState(D3DRS_ZENABLE,FALSE)) ||
       FAILED(hr=device->SetRenderState(D3DRS_CULLMODE,D3DCULL_NONE)) ||
       FAILED(hr=device->SetRenderState(D3DRS_DITHERENABLE,FALSE)) ||
       FAILED(hr=device->SetRenderState(D3DRS_SRGBWRITEENABLE,FALSE)) ||
       FAILED(hr=device->SetRenderState(D3DRS_ALPHABLENDENABLE,FALSE)) ||
       FAILED(hr=device->SetTextureStageState(0,D3DTSS_COLOROP,D3DTOP_SELECTARG1)) ||
       FAILED(hr=device->SetTextureStageState(0,D3DTSS_COLORARG1,D3DTA_DIFFUSE)) ||
       FAILED(hr=device->SetTextureStageState(0,D3DTSS_ALPHAOP,D3DTOP_SELECTARG1)) ||
       FAILED(hr=device->SetTextureStageState(0,D3DTSS_ALPHAARG1,D3DTA_DIFFUSE)) ||
       FAILED(hr=device->SetTextureStageState(1,D3DTSS_COLOROP,D3DTOP_DISABLE)))return fail(L"fixed-function state",hr);
    ComPtr<IDirect3DSurface9> readback;
    hr=device->CreateOffscreenPlainSurface(Width,Height,D3DFMT_X8R8G8B8,D3DPOOL_SYSTEMMEM,&readback,nullptr);
    if(FAILED(hr))return fail(L"create readback surface",hr);
    ShowWindow(window.handle,SW_SHOWNOACTIVATE);
    struct Vertex {float X,Y,Z,Rhw;DWORD Color;};
    for(unsigned frame=0;frame<Frames;frame++){
        MSG event{};
        while(PeekMessageW(&event,window.handle,0,0,PM_REMOVE))DispatchMessageW(&event);
        if(!IsWindowVisible(window.handle) || IsIconic(window.handle))return fail(L"test window hidden",E_ABORT);
        ComPtr<IDirect3DSurface9> back;
        if(FAILED(hr=device->GetBackBuffer(0,0,D3DBACKBUFFER_TYPE_MONO,&back)) ||
           FAILED(hr=device->SetRenderTarget(0,back.Get())) ||
           FAILED(hr=device->Clear(0,nullptr,D3DCLEAR_TARGET,0xff000000u|Background,1.0f,0)))return fail(L"prepare back buffer",hr);
        const DWORD color=0xff000000u|Foreground(frame);
        const Vertex vertices[]={{63.5f,39.5f,0.0f,1.0f,color},{255.5f,39.5f,0.0f,1.0f,color},
                                 {63.5f,139.5f,0.0f,1.0f,color},{255.5f,139.5f,0.0f,1.0f,color}};
        if(FAILED(hr=device->BeginScene()))return fail(L"BeginScene",hr);
        hr=device->DrawPrimitiveUP(D3DPT_TRIANGLESTRIP,2,vertices,sizeof(Vertex));
        HRESULT ended=device->EndScene();
        if(FAILED(hr) || FAILED(ended))return fail(L"fixed-function rectangle draw",FAILED(hr)?hr:ended);
        if(FAILED(hr=device->GetRenderTargetData(back.Get(),readback.Get())))return fail(L"GPU pixel readback",hr);
        D3DLOCKED_RECT locked{};
        if(FAILED(hr=readback->LockRect(&locked,nullptr,D3DLOCK_READONLY)))return fail(L"LockRect",hr);
        Difference difference{};
        bool valid=locked.Pitch>0 && size_t(locked.Pitch)<=SIZE_MAX/Height &&
            VerifyPixels(locked.pBits,size_t(locked.Pitch)*Height,size_t(locked.Pitch),frame,difference);
        HRESULT unlocked=readback->UnlockRect();
        if(!valid){
            swprintf_s(msg,512,L"%s / pixel mismatch on draw %u at (%u,%u), expected 0x%06X actual 0x%06X",
                route,frame+1,difference.X,difference.Y,difference.Expected,difference.Actual);return 0;
        }
        if(FAILED(unlocked))return fail(L"UnlockRect",unlocked);
        // Positive statuses, including occlusion, do not count as presents.
        hr=device->PresentEx(nullptr,nullptr,nullptr,nullptr,0);
        if(hr!=S_OK)return fail(L"PresentEx",hr);
    }
    wchar_t name[128]{};
    identity.Description[_countof(identity.Description)-1]=0;
    MultiByteToWideChar(CP_ACP,0,identity.Description,-1,name,_countof(name));
    swprintf_s(msg,512,L"%s / %s / %04X:%04X / %u pixels verified / accepted %u presents / %s",
        name,route,identity.VendorId,identity.DeviceId,Width*Height*Frames,Frames,
        GetModuleHandleW(L"d3d9on12.dll")?L"Windows D3D9On12 loaded":L"Windows D3D9 runtime");
    return 1;
}
