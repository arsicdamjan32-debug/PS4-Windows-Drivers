// SPDX-License-Identifier: MIT
// Test-only producer for both Win32 and x64. No driver installation or tracing.
#include "ps4_frame_channel.h"
#include <stdio.h>
#include <thread>
#include <vector>

#define CHECK(x) do { if(!(x)){fprintf(stderr,"Present channel failed on line %d\n",__LINE__);return 1;} } while(0)
static HWND window(unsigned n){return reinterpret_cast<HWND>(static_cast<ULONG_PTR>(n));}
static int emit(){
    auto *view=ps4_fc_open();CHECK(view);
    for(int count=0;count<4000 && !view->enabled;++count)Sleep(1);
    CHECK(view->enabled==1 && (ULONG)view->pid==GetCurrentProcessId());
    // One splash window followed by the game. Ignore hidden, invalid and
    // secondary streams. Sequence crosses UINT32_MAX at a ring boundary.
    for(unsigned n=0;n<160;++n){
        ps4_fc_publish(view,PS4_FC_WGL,window(n<10?1:2));
        if(n%8==0)ps4_fc_publish(view,PS4_FC_VK_GDI,window(3));
        if(n%16==0)ps4_fc_publish(view,PS4_FC_WGL,nullptr);
        Sleep(1);
    }
    ps4_fc_close(view);
    return 0;
}
int main(int argc,char**argv){
    if(argc==2 && !strcmp(argv[1],"child"))return emit();
    CHECK(argc==1);
    const WCHAR *env=L"PS4_PRESENT_CHANNEL";
    CHECK(SetEnvironmentVariableW(env,L"..\\invalid"));CHECK(!ps4_fc_open());
    CHECK(SetEnvironmentVariableW(env,L"0123456789abcdef0123456789abcdeZ"));CHECK(!ps4_fc_open());
    CHECK(SetEnvironmentVariableW(env,L"0123456789abcdef0123456789abcdefg"));CHECK(!ps4_fc_open());
    CHECK(SetEnvironmentVariableW(env,L"0123456789abcdef0123456789abcdef"));
    HANDLE h=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(ps4_frame_channel),
                                L"Local\\Liverpool.Present.0123456789abcdef0123456789abcdef");
    CHECK(h && GetLastError()!=ERROR_ALREADY_EXISTS);
    auto *c=static_cast<ps4_frame_channel*>(MapViewOfFile(h,FILE_MAP_WRITE,0,0,sizeof(ps4_frame_channel)));
    CHECK(c && !ps4_fc_open());
    LARGE_INTEGER freq;CHECK(QueryPerformanceFrequency(&freq));
    c->version=1;c->magic=PS4_FC_MAGIC;c->bytes=sizeof(*c);c->capacity=PS4_FC_CAPACITY;
    CHECK(!ps4_fc_open());c->frequency=freq.QuadPart;
    for(auto *field:{&c->version,&c->magic,&c->bytes,&c->capacity}){
        ++*field;CHECK(!ps4_fc_open());--*field;
    }
    auto p=ps4_fc_open();CHECK(p);
    ps4_fc_publish(p,PS4_FC_WGL,window(2));c->enabled=1;
    ps4_fc_publish(p,PS4_FC_VK,window(2));c->pid=(LONG)GetCurrentProcessId();c->enabled=0;
    ps4_fc_publish(p,PS4_FC_WGL,window(2));c->enabled=1;
    ps4_fc_publish(p,PS4_FC_WGL,nullptr);ps4_fc_publish(p,0xffffffff,window(2));
    CHECK(!c->written && !c->dropped);
    c->consumed=1;ps4_fc_publish(p,PS4_FC_WGL,window(2));CHECK(!c->written && c->dropped==1);
    c->writing=1;ps4_fc_publish(p,PS4_FC_WGL,window(2));CHECK(!c->written && c->dropped==2);c->writing=0;
    c->written=c->consumed=-1024;
    for(unsigned i=0;i<PS4_FC_CAPACITY+1024;++i)ps4_fc_publish(p,3+i%4,window(i+1));
    CHECK(c->written==1024 && c->dropped==1026);
    for(unsigned i=0;i<PS4_FC_CAPACITY;++i){
        auto &e=c->entries[(i+1024)%PS4_FC_CAPACITY];
        CHECK(e.qpc>0 && e.source==3+i%4 && e.window==i+1);
    }
    c->written=c->consumed=-1000;c->dropped=0;
    const unsigned iterations=250000;
    LONG done=0;std::vector<std::thread> workers;
    for(unsigned i=0;i<4;++i)workers.emplace_back([p,i,&done]{
        for(unsigned n=0;n<iterations;++n)ps4_fc_publish(p,3+i,window(i+1));
        InterlockedIncrement(&done);
    });
    unsigned read=0;bool valid=true;LONGLONG last=0;
    for(;;){
        LONG finished=InterlockedCompareExchange(&done,0,0);
        ULONG end=(ULONG)InterlockedCompareExchange(&c->written,0,0);
        ULONG cursor=(ULONG)c->consumed;
        if(end-cursor>PS4_FC_CAPACITY){valid=false;break;}
        while(cursor!=end){
            const auto &entry=c->entries[cursor++%PS4_FC_CAPACITY];
            valid&=entry.source>=3 && entry.source<=6 && entry.window+2==entry.source && entry.qpc>=last;
            last=entry.qpc;++read;
        }
        InterlockedExchange(&c->consumed,(LONG)cursor);
        if(finished==4)break;
        SwitchToThread();
    }
    for(auto &worker:workers)worker.join();
    CHECK(valid && read>0 && read+(ULONG)c->dropped==4*iterations);
    printf("PASS %u-bit channel, %u committed + %lu dropped = %u simultaneous attempts, backpressure and sequence wrap\n",
           (unsigned)(sizeof(void*)*8),read,(ULONG)c->dropped,4*iterations);
    ps4_fc_close(p);ps4_fc_close(c);CloseHandle(h);CHECK(!ps4_fc_open());
    return 0;
}
