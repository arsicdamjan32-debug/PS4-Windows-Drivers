// Windows development host only. A hidden off-screen swap chain exercises the optional ETW listener.
#include <windows.h>
#include <d3d11.h>
#include <stdio.h>
#include <wrl/client.h>
#ifdef NDEBUG
#undef NDEBUG
#endif
#include <cassert>
#define API extern "C"
#include "../src/Frames.h"
int main(){
    using Microsoft::WRL::ComPtr;
    FrameTrace sample;
    sample.pid=GetCurrentProcessId();
    EVENT_RECORD r{};r.UserContext=&sample;r.EventHeader.ProviderId=sample.Provider();
    r.EventHeader.ProcessId=sample.pid;r.EventHeader.EventDescriptor.Id=42;
    UINT data[4]={0,0,DXGI_PRESENT_TEST};r.UserData=data;r.UserDataLength=sizeof(data);
    FrameTrace::Record(&r);assert(!sample.write);data[2]=0;
    for(int i=0;i<2050;i++){r.EventHeader.TimeStamp.QuadPart=i;FrameTrace::Record(&r);}
    LONG64 ticks[2048];unsigned lost;
    assert(ReadFrames(&sample,ticks,2048,&lost)==2048 && lost==2 && ticks[0]==2 && ticks[2047]==2049);
    puts("PASS ETW frame ring overrun and DXGI_PRESENT_TEST filter");
    FrameTrace fallback;
    fallback.pid=sample.pid;r.UserContext=&fallback;
    auto& h=r.EventHeader;h.ProviderId=fallback.KernelProvider();h.EventDescriptor.Id=184;h.EventDescriptor.Version=1;
    UINT present[11]={};r.UserData=present;r.UserDataLength=sizeof(present);
    present[5]=4;present[6]=1;FrameTrace::Record(&r);assert(!fallback.write);
    present[6]=0;present[5]=0x00200004;FrameTrace::Record(&r);assert(!fallback.write);
    present[5]=4;--r.UserDataLength;FrameTrace::Record(&r);assert(!fallback.write);
    ++r.UserDataLength;++h.ProcessId;FrameTrace::Record(&r);assert(!fallback.write);--h.ProcessId;
    ++h.EventDescriptor.Version;FrameTrace::Record(&r);assert(!fallback.write);--h.EventDescriptor.Version;
    h.TimeStamp.QuadPart=60;FrameTrace::Record(&r);
    h.Flags=EVENT_HEADER_FLAG_32_BIT_HEADER;r.UserDataLength=32;present[4]=1;present[5]=0;
    h.TimeStamp.QuadPart=70;FrameTrace::Record(&r);
    unsigned source=0;
    assert(ReadFrameEvents(&fallback,ticks,2048,&lost,&source)==2 && !lost && source==2 && ticks[0]==60 && ticks[1]==70);
    // Late DXGI events supersede any queued kernel measurements exactly once.
    h.TimeStamp.QuadPart=80;FrameTrace::Record(&r);
    h.EventDescriptor.Id=42;h.ProviderId=fallback.Provider();h.TimeStamp.QuadPart=90;FrameTrace::Record(&r);
    h.EventDescriptor.Id=184;h.ProviderId=fallback.KernelProvider();h.TimeStamp.QuadPart=91;FrameTrace::Record(&r);
    assert(ReadFrameEvents(&fallback,ticks,2048,&lost,&source)==1 && !lost && source==1 && ticks[0]==90);
    puts("PASS filtered DxgKrnl v1 presents for both pointer widths and no double-counting after DXGI takes over");
    ULONG error;auto t=TraceFrames(sample.pid,&error);
    if(!t){printf("SKIP live session (error %lu)\n",error);return 0;}
    HWND w=CreateWindowExW(0,L"STATIC",L"Liverpool test",WS_POPUP,-10000,-10000,64,64,nullptr,nullptr,nullptr,nullptr);
    DXGI_SWAP_CHAIN_DESC desc{};desc.BufferDesc.Width=desc.BufferDesc.Height=64;desc.BufferDesc.Format=DXGI_FORMAT_R8G8B8A8_UNORM;
    desc.SampleDesc.Count=1;desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.BufferCount=2;desc.OutputWindow=w;desc.Windowed=TRUE;
    ComPtr<IDXGISwapChain> swap;ComPtr<ID3D11Device> device;
    HRESULT hr=D3D11CreateDeviceAndSwapChain(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,&desc,&swap,&device,nullptr,nullptr);
    if(SUCCEEDED(hr))for(int i=0;i<50;i++){swap->Present(0,0);Sleep(10);}
    Sleep(1600);int n=ReadFrames(t,ticks,2048,&lost);EndFrames(t);DestroyWindow(w);
    printf("DXGI host hr=%lx, %d timestamps, %u lost\n",hr,n,lost);return n>1 && !lost?0:1;
}
