// SPDX-License-Identifier: MIT
#pragma once
// Run only in the bounded diagnostic child. D3D12 is optional on minimal images.
#include <d3d12.h>
#include "PatternCheck.h"
namespace {
struct ProbeWindow12 {
    HWND hwnd{};
    HANDLE done{};
    ~ProbeWindow12(){if(done)CloseHandle(done);if(hwnd && IsWindow(hwnd))DestroyWindow(hwnd);}
};
static D3D12_RESOURCE_BARRIER transition12(ID3D12Resource* buffer,D3D12_RESOURCE_STATES before,D3D12_RESOURCE_STATES after){
    D3D12_RESOURCE_BARRIER b{};b.Type=D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    b.Transition.pResource=buffer;b.Transition.StateBefore=before;b.Transition.StateAfter=after;
    b.Transition.Subresource=D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    return b;
}
}
// Verify the requested physical LUID, both engines, a graphics PSO, alternating
// tile shaders, every byte of each readback and the DXGI present count. The
// WARP control is an explicit test and can never pass the PS4 route.
API int Dx12Test(int host,wchar_t* msg){
    if(!msg || host<0 || host>2)return 0;
    const bool warp=host==2;
    const wchar_t* route=warp?L"D3D12 WARP (software)":host?L"Host D3D12":L"PS4 D3D12";
    DxLibrary runtime(L"d3d12.dll");
    auto create=runtime.entry<decltype(&D3D12CreateDevice)>("D3D12CreateDevice");
    auto serialize=runtime.entry<decltype(&D3D12SerializeRootSignature)>("D3D12SerializeRootSignature");
    if(!create || !serialize){wcscpy_s(msg,512,L"System D3D12 runtime unavailable. Check the Windows image.");return 0;}
    constexpr UINT width=320,height=180,passes=4;
    ProbeWindow12 win;
    ComPtr<IDXGIFactory4> factory;
    ComPtr<IDXGIAdapter1> adapter;
    ComPtr<ID3D12Device> device;
    DXGI_ADAPTER_DESC1 desc{};
    auto fail=[&](const wchar_t* step,HRESULT hr){
        HRESULT removed=device?device->GetDeviceRemovedReason():S_OK;
        if(FAILED(removed))swprintf_s(msg,512,L"%s / %s failed 0x%08X / removed 0x%08X",route,step,UINT(hr),UINT(removed));
        else swprintf_s(msg,512,L"%s / %s failed 0x%08X",route,step,UINT(hr));
        return 0;
    };
#define CHECK12(what,call) do { HRESULT result12=(call); if(FAILED(result12))return fail(what,result12); } while(0)
    if(warp){
        CHECK12(L"DXGI factory",CreateDXGIFactory1(IID_PPV_ARGS(&factory)));
        CHECK12(L"explicit software adapter",factory->EnumWarpAdapter(IID_PPV_ARGS(&adapter)));
    }else{
        DxSelection match(host!=0);
        if(!host && !dxStageReady(match,msg))return 0;
        if(!match.render)return fail(L"DXGI hardware match",DXGI_ERROR_NOT_FOUND);
        adapter=match.render;
        CHECK12(L"DXGI factory",adapter->GetParent(IID_PPV_ARGS(&factory)));
        CHECK12(L"adapter description",adapter->GetDesc1(&desc));
        if(!localHardware(desc) || !sameLuid(desc.AdapterLuid,match.luid) ||
            (!host && (desc.VendorId!=(match.pci&0xffff) || desc.DeviceId!=(match.pci>>16))))
            return fail(L"local adapter identity",E_UNEXPECTED);
    }
    CHECK12(L"adapter description",adapter->GetDesc1(&desc));
    if(warp && !softwareAdapter(desc))return fail(L"WARP identity",E_UNEXPECTED);
    CHECK12(L"D3D12CreateDevice FL11_0",create(adapter.Get(),D3D_FEATURE_LEVEL_11_0,IID_PPV_ARGS(&device)));
    if(!sameLuid(device->GetAdapterLuid(),desc.AdapterLuid))return fail(L"device LUID",E_UNEXPECTED);
    if(!host){
        if(!GetModuleHandleW(L"amdgpu_wddm_d3d12.dll") || !GetModuleHandleW(L"amdgpu_wddm_vkd3d.dll") ||
           !GetModuleHandleW(L"amdgpu_wddm_radv_d3d12.dll"))return fail(L"native D3D12 shell, VKD3D and hosted RADV modules",E_NOINTERFACE);
        route=L"D3D12 via VKD3D + RADV";
    }
    D3D_FEATURE_LEVEL levels[]={D3D_FEATURE_LEVEL_12_1,D3D_FEATURE_LEVEL_12_0,D3D_FEATURE_LEVEL_11_1,D3D_FEATURE_LEVEL_11_0};
    D3D12_FEATURE_DATA_FEATURE_LEVELS supported{_countof(levels),levels,D3D_FEATURE_LEVEL_11_0};
    if(FAILED(device->CheckFeatureSupport(D3D12_FEATURE_FEATURE_LEVELS,&supported,sizeof(supported))))
        supported.MaxSupportedFeatureLevel=D3D_FEATURE_LEVEL_11_0;
    D3D12_COMMAND_QUEUE_DESC q{};q.Type=D3D12_COMMAND_LIST_TYPE_DIRECT;
    ComPtr<ID3D12CommandQueue> queue;
    CHECK12(L"direct queue",device->CreateCommandQueue(&q,IID_PPV_ARGS(&queue)));
    ComPtr<ID3D12CommandAllocator> allocator;
    CHECK12(L"allocator",device->CreateCommandAllocator(q.Type,IID_PPV_ARGS(&allocator)));
    ComPtr<ID3D12Fence> fence;
    CHECK12(L"fence",device->CreateFence(0,D3D12_FENCE_FLAG_NONE,IID_PPV_ARGS(&fence)));
    win.done=CreateEventW(nullptr,FALSE,FALSE,nullptr);
    if(!win.done)return fail(L"fence event",HRESULT_FROM_WIN32(GetLastError()));
    D3D12_ROOT_SIGNATURE_DESC root{};root.Flags=D3D12_ROOT_SIGNATURE_FLAG_ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT;
    ComPtr<ID3DBlob> blob,errors;
    CHECK12(L"root signature serialization",serialize(&root,D3D_ROOT_SIGNATURE_VERSION_1,&blob,&errors));
    ComPtr<ID3D12RootSignature> signature;
    CHECK12(L"root signature",device->CreateRootSignature(0,blob->GetBufferPointer(),blob->GetBufferSize(),IID_PPV_ARGS(&signature)));
    D3D12_GRAPHICS_PIPELINE_STATE_DESC pso{};
    pso.pRootSignature=signature.Get();pso.VS={pattern_vs,sizeof(pattern_vs)};
    pso.RasterizerState.FillMode=D3D12_FILL_MODE_SOLID;pso.RasterizerState.CullMode=D3D12_CULL_MODE_NONE;
    pso.RasterizerState.DepthClipEnable=TRUE;
    auto& blend=pso.BlendState.RenderTarget[0];
    blend.SrcBlend=blend.SrcBlendAlpha=D3D12_BLEND_ONE;blend.DestBlend=blend.DestBlendAlpha=D3D12_BLEND_ZERO;
    blend.BlendOp=blend.BlendOpAlpha=D3D12_BLEND_OP_ADD;blend.LogicOp=D3D12_LOGIC_OP_NOOP;
    blend.RenderTargetWriteMask=D3D12_COLOR_WRITE_ENABLE_ALL;
    pso.SampleMask=UINT_MAX;pso.SampleDesc.Count=1;
    pso.PrimitiveTopologyType=D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
    pso.NumRenderTargets=1;pso.RTVFormats[0]=DXGI_FORMAT_R8G8B8A8_UNORM;
    ComPtr<ID3D12PipelineState> pipelines[2];
    for(UINT n=0;n<2;++n){
        pso.PS=n?D3D12_SHADER_BYTECODE{pattern_inverse,sizeof(pattern_inverse)}:D3D12_SHADER_BYTECODE{pattern_tiles,sizeof(pattern_tiles)};
        CHECK12(L"graphics pipeline",device->CreateGraphicsPipelineState(&pso,IID_PPV_ARGS(&pipelines[n])));
    }
    RECT work{};if(!SystemParametersInfoW(SPI_GETWORKAREA,0,&work,0))return fail(L"desktop",HRESULT_FROM_WIN32(GetLastError()));
    win.hwnd=CreateWindowExW(WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW,L"STATIC",L"Liverpool D3D12",WS_POPUP,
        work.left+(work.right-work.left-int(width))/2,work.top+(work.bottom-work.top-int(height))/2,
        width,height,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    if(!win.hwnd)return fail(L"test window",HRESULT_FROM_WIN32(GetLastError()));
    DXGI_SWAP_CHAIN_DESC1 config{};config.Width=width;config.Height=height;config.Format=pso.RTVFormats[0];
    config.SampleDesc.Count=1;config.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;config.BufferCount=2;
    config.SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD;
    ComPtr<IDXGISwapChain1> base;
    CHECK12(L"windowed swap chain",factory->CreateSwapChainForHwnd(queue.Get(),win.hwnd,&config,nullptr,nullptr,&base));
    ComPtr<IDXGISwapChain3> swap;CHECK12(L"swap chain 3",base.As(&swap));
    D3D12_DESCRIPTOR_HEAP_DESC dh{};dh.Type=D3D12_DESCRIPTOR_HEAP_TYPE_RTV;dh.NumDescriptors=2;
    ComPtr<ID3D12DescriptorHeap> heap;CHECK12(L"RTV heap",device->CreateDescriptorHeap(&dh,IID_PPV_ARGS(&heap)));
    ComPtr<ID3D12Resource> buffers[2];D3D12_CPU_DESCRIPTOR_HANDLE rt[2]{};
    for(UINT i=0;i<2;++i){
        CHECK12(L"back buffer",swap->GetBuffer(i,IID_PPV_ARGS(&buffers[i])));
        rt[i]=heap->GetCPUDescriptorHandleForHeapStart();rt[i].ptr+=SIZE_T(i)*device->GetDescriptorHandleIncrementSize(dh.Type);
        device->CreateRenderTargetView(buffers[i].Get(),nullptr,rt[i]);
    }
    auto surface=buffers[0]->GetDesc();
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT layout{};UINT rows=0;UINT64 rowBytes=0,bytes=0;
    device->GetCopyableFootprints(&surface,0,1,0,&layout,&rows,&rowBytes,&bytes);
    const auto pitch=layout.Footprint.RowPitch;
    if(rows!=height || rowBytes!=width*4 || layout.Offset || pitch<rowBytes || bytes>16ull*1024*1024 ||
       bytes<SIZE_T(pitch)*(height-1)+rowBytes)return fail(L"readback layout",E_UNEXPECTED);
    D3D12_HEAP_PROPERTIES props{};props.Type=D3D12_HEAP_TYPE_READBACK;props.CreationNodeMask=props.VisibleNodeMask=1;
    D3D12_RESOURCE_DESC read{};read.Dimension=D3D12_RESOURCE_DIMENSION_BUFFER;read.Width=bytes;read.Height=1;
    read.DepthOrArraySize=read.MipLevels=1;read.SampleDesc.Count=1;read.Layout=D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    ComPtr<ID3D12Resource> result;
    CHECK12(L"readback buffer",device->CreateCommittedResource(&props,D3D12_HEAP_FLAG_NONE,&read,D3D12_RESOURCE_STATE_COPY_DEST,nullptr,IID_PPV_ARGS(&result)));
    ComPtr<ID3D12GraphicsCommandList> cmd;
    CHECK12(L"graphics list",device->CreateCommandList(0,q.Type,allocator.Get(),pipelines[0].Get(),IID_PPV_ARGS(&cmd)));
    ShowWindow(win.hwnd,SW_SHOWNOACTIVATE);
    UINT first=0,last=0;
    for(UINT i=0;i<passes;++i){
        if(i){
            CHECK12(L"allocator reuse",allocator->Reset());
            CHECK12(L"list reuse",cmd->Reset(allocator.Get(),pipelines[i&1].Get()));
        }
        UINT index=swap->GetCurrentBackBufferIndex();if(index>=2)return fail(L"swap index",E_UNEXPECTED);
        auto* back=buffers[index].Get();
        D3D12_VIEWPORT viewport{0,0,float(width),float(height),0,1};D3D12_RECT scissor{0,0,width,height};
        cmd->SetGraphicsRootSignature(signature.Get());cmd->RSSetViewports(1,&viewport);cmd->RSSetScissorRects(1,&scissor);
        auto barrier=transition12(back,D3D12_RESOURCE_STATE_PRESENT,D3D12_RESOURCE_STATE_RENDER_TARGET);
        cmd->ResourceBarrier(1,&barrier);cmd->OMSetRenderTargets(1,&rt[index],FALSE,nullptr);
        cmd->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);cmd->DrawInstanced(3,1,0,0);
        barrier=transition12(back,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_COPY_SOURCE);
        cmd->ResourceBarrier(1,&barrier);
        D3D12_TEXTURE_COPY_LOCATION dst{},src{};dst.pResource=result.Get();dst.Type=D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
        dst.PlacedFootprint=layout;src.pResource=back;src.Type=D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
        cmd->CopyTextureRegion(&dst,0,0,0,&src,nullptr);
        barrier=transition12(back,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_PRESENT);
        cmd->ResourceBarrier(1,&barrier);CHECK12(L"close graphics list",cmd->Close());
        ID3D12CommandList* lists[]={cmd.Get()};queue->ExecuteCommandLists(1,lists);
        const HRESULT present=swap->Present(1,0);
        const UINT64 point=i+1;
        CHECK12(L"queue signal",queue->Signal(fence.Get(),point));
        CHECK12(L"fence registration",fence->SetEventOnCompletion(point,win.done));
        DWORD waited=WaitForSingleObject(win.done,3000);
        if(waited!=WAIT_OBJECT_0)return fail(L"fence wait",waited==WAIT_TIMEOUT?DXGI_ERROR_WAIT_TIMEOUT:HRESULT_FROM_WIN32(GetLastError()));
        const UINT64 completed=fence->GetCompletedValue();
        if(completed!=point)return fail(L"fence value",E_UNEXPECTED);
        if(present!=S_OK)return fail(L"Present(1,0)",present);
        CHECK12(L"present count",swap->GetLastPresentCount(i?&last:&first));
        D3D12_RANGE range{0,SIZE_T(bytes)},unused{};void* memory=nullptr;
        CHECK12(L"map readback",result->Map(0,&range,&memory));
        const auto checked=LiverpoolPattern::Check(memory,SIZE_T(bytes),width,height,pitch,(i&1)!=0);
        result->Unmap(0,&unused);
        if(!checked.layoutValid)return fail(L"mapped readback layout",E_UNEXPECTED);
        if(!checked.passed()){
            // Keep byte-exact rejection. The first bad coordinate alone cannot
            // distinguish swizzling, stale data, a bad row stride or corruption.
            swprintf_s(msg,512,L"%s / pixel mismatch on draw %u at (%u,%u) / expected RGBA %02X,%02X,%02X,%02X / actual %02X,%02X,%02X,%02X / %llu of %llu pixels wrong / rows %u-%u (%u) / pitch %u, row bytes %llu, readback %llu, buffer %u / fence %llu/%llu / removed 0x%08X",
                route,i+1,checked.firstX,checked.firstY,
                checked.expected[0],checked.expected[1],checked.expected[2],checked.expected[3],
                checked.actual[0],checked.actual[1],checked.actual[2],checked.actual[3],
                static_cast<unsigned long long>(checked.mismatches),static_cast<unsigned long long>(checked.pixels),
                checked.firstY,checked.lastY,checked.badRows,pitch,
                static_cast<unsigned long long>(rowBytes),static_cast<unsigned long long>(bytes),index,
                static_cast<unsigned long long>(completed),static_cast<unsigned long long>(point),UINT(device->GetDeviceRemovedReason()));
            return 0;
        }
    }
    if(last-first!=passes-1)return fail(L"present progress",E_UNEXPECTED);
    CHECK12(L"device after presentation",device->GetDeviceRemovedReason());
    UINT level=UINT(supported.MaxSupportedFeatureLevel);
    swprintf_s(msg,512,L"%s / %s / FL %u_%u / %u draws, fences and presents / %u pixels verified",desc.Description,route,level>>12,(level>>8)&15,passes,width*height*passes);
    return 1;
#undef CHECK12
}
