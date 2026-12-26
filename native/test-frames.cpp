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
