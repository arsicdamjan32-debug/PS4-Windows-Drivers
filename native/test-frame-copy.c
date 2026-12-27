// SPDX-License-Identifier: MIT
// Exercise the two generated SDMA1 callers. Model a previous owner closing
// the path between the unlocked check and this caller acquiring the mutex.
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "liverpool_pure.h"
typedef LVP_U32 ULONG;
typedef long long LONGLONG;
typedef struct { long left,top,right,bottom; } RECT;
#define _IRQL_requires_(x)
typedef long LONG;
typedef unsigned long long ULONGLONG;
typedef int BOOLEAN;
typedef struct {
    void* Mmio;
    int SdmaRunning, PagingStarted;
    ULONGLONG VramMcBase, VramLength;
    struct { LONGLONG QuadPart; } VramPhysical;
    int VramEnabled;
} LVP_HW;
typedef LVP_HW BC250_DEVICE;
#define Hw(device) (device)
#define _Inout_
#define TRUE 1
#define FALSE 0
#define PASSIVE_LEVEL 0
#define KeGetCurrentIrql() PASSIVE_LEVEL
#define GuardLog(...) ((void)0)
#define InterlockedIncrement(p) (++*(p))
#define InterlockedExchange(p,v) (*(p)=(v))
#define LVP_FRAME_COPY_CHUNK 0x100000u
static unsigned char vram[3*4096], expected[3*4096];
static int emulate,packets,failBatch;
static void execute(const LVP_HW* hw,const ULONG* cmd,ULONG n){
    assert(n<=104 && n%13==0);
    for(ULONG at=0;at<n;at+=13){
        const ULONG *p=cmd+at;
        const ULONGLONG src=(((ULONGLONG)p[2]<<32)|p[1])-hw->VramMcBase;
        const ULONGLONG dst=(((ULONGLONG)p[7]<<32)|p[6])-hw->VramMcBase;
        ULONG sp=((p[4]>>16)+1)*4,dp=((p[9]>>16)+1)*4,w=(p[11]&65535u)*4,h=p[11]>>16;
        assert(p[0]==(LvpSdmaPacket(LVP_SDMA_OPCODE_COPY,4,0)|(2u<<29)));
        assert(!p[3] && !p[8] && p[12]==1 && w && h && w<=sp && w<=dp);
        assert(src<4096 && dst>=4096 && dst<sizeof(vram));
        for(ULONG y=0;y<h;y++){
            assert(src+y*sp+w<=4096 && dst+y*dp+w<=sizeof(vram));
            memcpy(vram+dst+y*dp,vram+src+y*sp,w);
        }
        ++packets;
    }
}
static int g_FrameCopyMutex, g_FrameCopyClosed, g_LiverpoolSubWindowCopy;
static LONG g_FrameCopies, g_FrameCopyMaxUs;
static int acquired, submitted, closeWhileWaiting;
static void ExAcquireFastMutex(int* lock){
    assert(lock==&g_FrameCopyMutex && !*lock);
    if(closeWhileWaiting)g_FrameCopyClosed=1;
    *lock=1; ++acquired;
}
static void ExReleaseFastMutex(int* lock){
    assert(lock==&g_FrameCopyMutex && *lock); *lock=0;
}
static BOOLEAN LvpFrameCopyBatch(LVP_HW* hw, ULONG* packet, ULONG n, ULONG* waited){
    assert(hw && packet && n && g_FrameCopyMutex && !g_FrameCopyClosed);
    *waited=1; ++submitted;
    if(failBatch && submitted==failBatch){g_FrameCopyClosed=1;return FALSE;}
    if(emulate)execute(hw,packet,n);
    return TRUE;
}
#include "frame-copy.inc"
#define ExInitializeFastMutex(m) (*(m)=0)
static void startCopy(LVP_HW* hw) {
#include "frame-reset.inc"
}

static unsigned seed=1337;
static unsigned randomn(unsigned n){seed=1664525*seed+1013904223;return (seed>>8)%n;}
static void windowTests(unsigned trials){
    BC250_DEVICE device={&device,1,1,0xf00000000ull,sizeof(vram),{0x100000000ll},1};
    const ULONGLONG base=(ULONGLONG)device.VramPhysical.QuadPart;
    PS4_BLIT_SURFACE src={base,4096,19,17,92},dst={base+4096,4096,19,17,112},post={base+8192,4096,19,17,80};
    RECT whole={0,0,19,17}, damage[35];
    ULONG rows=0;
    emulate=1;g_FrameCopyClosed=closeWhileWaiting=submitted=0;g_LiverpoolSubWindowCopy=1;
    for(ULONG i=0;i<4096;i++)vram[i]=(unsigned char)randomn(256);
    for(int i=0;i<35;i++)damage[i]=(RECT){i%19,i%17,i%19+1,i%17+1};
    assert(Ps4SdmaBlit(&device,&src,&dst,NULL,&whole,&whole,damage,8,&rows));
    assert(rows==8 && packets==8 && submitted==1);
    submitted=packets=0;
    assert(Ps4SdmaBlit(&device,&src,&dst,&post,&whole,&whole,damage,35,&rows));
    assert(rows==35 && packets==70 && submitted==9);
    for(int reject=0;reject<16;reject++){
        PS4_BLIT_SURFACE a=src,b=dst,c=post;
        RECT box=whole;
        submitted=0;packets=0;
        if(!reject)a.Physical=base-4;
        if(reject==1)b.Pitch=75;
        if(reject==2)c.Pitch=78;
        if(reject==3)c.Physical+=4;
        if(reject==4)a.Pitch=65540;
        if(reject==5)b.Length=(b.Height-1)*b.Pitch+b.Width*4-1;
        if(reject==6)c.Height--;
        if(reject==7)b.Physical=a.Physical+32;
        if(reject==8)c.Physical=b.Physical;
        if(reject==9)box.bottom++;
        if(reject==10)a.Width=0;
        if(reject==11)c.Physical=~0ull-1023;
        closeWhileWaiting=reject==12;g_LiverpoolSubWindowCopy=reject!=13;
        if(reject==14)device.VramMcBase=~0ull-255;
        assert(!Ps4SdmaBlit(&device,&a,&b,&c,&box,&whole,reject==15?NULL:damage,3,&rows));
        assert(!packets && !submitted && !g_FrameCopyMutex);
        device.VramMcBase=0xf00000000ull;g_FrameCopyClosed=0;
    }
    failBatch=2;
    assert(!Ps4SdmaBlit(&device,&src,&dst,NULL,&whole,&whole,damage,31,&rows));
    assert(g_FrameCopyClosed && !g_FrameCopyMutex && submitted==2 && packets==8);
    failBatch=g_FrameCopyClosed=0;
    for(unsigned trial=0;trial<trials;trial++){
        const unsigned count=1+randomn(35),mirror=randomn(2);
        const long dx=(long)randomn(19)-9,dy=(long)randomn(17)-8;
        RECT out={(long)randomn(9)-5,(long)randomn(9)-5,13+(long)randomn(10),12+(long)randomn(10)};
        RECT in={out.left+dx,out.top+dy,out.right+dx,out.bottom+dy};
        src.Pitch=76+randomn(25)*4;dst.Pitch=76+randomn(25)*4;post.Pitch=76+randomn(25)*4;
        memset(vram+4096,0xa5,8192);memcpy(expected,vram,sizeof(vram));
        ULONG active=0;
        for(unsigned i=0;i<count;++i){
            const long x=(long)randomn(32)-6,y=(long)randomn(30)-6;
            RECT r={x,y,x+(long)randomn(15),y+(long)randomn(12)};
            if(i==0 && !(trial%17))r=(RECT){-2147483647L-1,-2147483647L-1,2147483647L,2147483647L};
            damage[i]=r;
            int touched=0;
            for(int b=0;b<17;++b)if(b>=r.top && b<r.bottom && b>=out.top && b<out.bottom && b+dy>=0 && b+dy<17)
                for(int a=0;a<19;++a)if(a>=r.left && a<r.right && a>=out.left && a<out.right && a+dx>=0 && a+dx<19){
                    unsigned char *pixel=vram+(b+dy)*src.Pitch+4*(a+dx);
                    memcpy(expected+4096+b*dst.Pitch+4*a,pixel,4);
                    if(mirror)memcpy(expected+8192+b*post.Pitch+4*a,pixel,4);
                    touched=1;
                }
            active+=touched;
        }
        packets=submitted=0;
        assert(Ps4SdmaBlit(&device,&src,&dst,mirror?&post:NULL,&in,&out,damage,count,&rows));
        assert((unsigned)packets==active*(1+mirror) && submitted==(packets+7)/8);
        assert(!memcmp(expected,vram,sizeof(vram)) && !g_FrameCopyMutex);
    }
    printf("PASS %u exact SDMA blits, different pitches, clipping, mirror, canaries, 8 windows per fence, bad spans, timeout\n",trials);
}
int main(int argc,char** argv){
    BC250_DEVICE device={&device,1,0,0x100000000ull,8192};
    const ULONGLONG base=device.VramMcBase;
    assert(!LiverpoolFrameCopy(&device,base,base+4096,32));
    g_FrameCopyClosed=1;
    startCopy(&device);
    assert(!g_FrameCopyClosed && device.PagingStarted);
    // A final row may end exactly at the last VRAM byte. A one-byte
    // overrun on either span must be rejected before lock acquisition.
    assert(Ps4CopyRange(&device,base+4096,128,128,32));
    assert(!LiverpoolFrameCopy(&device,base-1,base+4096,64));
    assert(!LiverpoolFrameCopy(&device,base,base+4097,4096));
    assert(!LiverpoolRectCopy(&device,base+4097,128,base,128,128,32));
    assert(!LiverpoolRectCopy(&device,base,128,base+4097,128,128,32));
    assert(!LiverpoolRectCopy(&device,base,127,base+4096,128,128,32));
    assert(!LiverpoolRectCopy(&device,base,128,base+4096,127,128,32));
    assert(!LiverpoolRectCopy(&device,base,0xffffffffu,base+4096,128,4,16384));
    device.VramMcBase=~0ull-255;
    assert(!Ps4CopyRange(&device,~0ull-127,128,128,2));
    assert(!acquired && !submitted);
    device.VramMcBase=0;
    puts("PASS fresh paging startup, exact VRAM aperture end, row stride, address overflow and guard rejection");
    for(int path=0;path<3;++path){
        g_LiverpoolSubWindowCopy=path==1;
        for(closeWhileWaiting=0;closeWhileWaiting<2;++closeWhileWaiting){
            g_FrameCopyClosed=acquired=submitted=0;
            int ok=path==0 ? LiverpoolFrameCopy(&device,0,4096,1024) :
                LiverpoolRectCopy(&device,0,128,4096,128,64,17);
            assert(ok==!closeWhileWaiting && acquired==1 && !g_FrameCopyMutex);
            assert(submitted==(closeWhileWaiting ? 0 : path==2 ? 2 : 1));
        }
    }
    puts("PASS frame, sub-window and row copies reject closure during lock acquisition");
    if(argc>2)seed=(unsigned)strtoul(argv[2],NULL,10);
    windowTests(argc>1?(unsigned)strtoul(argv[1],NULL,10):65536);
    return 0;
}
