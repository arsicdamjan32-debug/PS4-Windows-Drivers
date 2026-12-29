// SPDX-License-Identifier: MIT
// Exercise the generated Present with a deterministic copy engine. A timed
// out copy owns its surfaces until reset, even if an earlier batch finished.
#include <assert.h>
#include <stdio.h>
#include <stdint.h>
typedef long LONG;
typedef long long LONGLONG;
typedef unsigned long ULONG;
typedef unsigned int UINT;
typedef unsigned long long ULONGLONG,ULONG_PTR,SIZE_T;
typedef unsigned char UCHAR,*PUCHAR;
typedef int BOOLEAN;
typedef void *PVOID,*HANDLE;
typedef struct {long left,top,right,bottom;} RECT;
typedef struct {LONGLONG QuadPart;} PHYSICAL_ADDRESS;
typedef struct {ULONG Width,Height,Pitch;PHYSICAL_ADDRESS PhysicAddress;} DXGK_DISPLAY_INFORMATION;
typedef struct {
    int Calls[1],BlitSkips,BlitTranslations,BlitGate,BlitSeeds,Blits,BlitRowsLast,BlitRowsMax;
    int BlitReadingLast,BlitWidthLast,BlitHeightLast,BlitPitchLast,BlitSubRectsLast;
    int BlitsToFlip,BlitsToFirmware,BlitsMapFailed,PrimarySequence,PrimaryPitch,PrimaryPlaneFormat;
    LONGLONG BlitSourceLast;
    PHYSICAL_ADDRESS PrimaryAddress;
} BC250_WDDM;
typedef struct {
    BC250_WDDM* Wddm;
    int Started,ModeActive,SourceVisible;
    int RuntimePostValid,RuntimeDisplayChanged,Liverpool,FullWddm,VramEnabled,VidPnFlipEnabled,DcnDiverged,DcnFirmwareKnown;
    DXGK_DISPLAY_INFORMATION Post,RuntimePost;
    UCHAR *Framebuffer,*RuntimeFramebuffer;
    SIZE_T FramebufferLength,RuntimeFramebufferLength,VramLength;
    ULONGLONG VramMcBase,DcnScanoutSeedAddress,DcnScanoutMapAddress,DcnFirmwareAddress;
    PHYSICAL_ADDRESS VramPhysical;
} BC250_DEVICE;
typedef struct {ULONG Width,Height,Pitch,Format;ULONGLONG Size;} BC250_WDDM_ALLOCATION_PRIVATE;
typedef struct {BC250_DEVICE* Device;BC250_WDDM_ALLOCATION_PRIVATE Allocation;ULONG AllocationListSize,RootPhysical;} BC250_WDDM_OBJECT;
typedef struct {const ULONGLONG* pAllocationList;RECT SrcRect,DstRect;UINT SubRectCnt;const RECT* pDstSubRects;} DXGKARG_PRESENT;
#define _In_
#define _IRQL_requires_(x)
#define TRUE 1
#define FALSE 0
#define PASSIVE_LEVEL 0
#define MAXULONGLONG UINT64_MAX
#define WddmDdiPresent 0
#define BC250_WDDM_LOG_CALLS 1
#define DXGK_PRESENT_MAX_INDEX 2
#define BC250_WDDM_SEGMENT_VRAM 1
#define PAGE_SIZE 4096
#define PAGE_READONLY 1
#define PAGE_READWRITE 2
#define KeGetCurrentIrql() PASSIVE_LEVEL
#define GuardLog(...) ((void)0)
#define C_ASSERT(x)
#define InterlockedIncrement(p) (++*(p))
#define InterlockedIncrement64(p) (++*(p))
#define InterlockedExchange(p,v) (*(p)=(v))
#define InterlockedExchange64(p,v) (*(p)=(v))
#define DisplaySourceWidth(d) (d)->Post.Width
#define DisplaySourceHeight(d) (d)->Post.Height
#define WddmLinearColorFormat(f) 1
#define WddmRedFirst(f) ((f)==2)
#define Bc250PresentVramRange(c,t,v,n,a,b) (*(a)=(v),*(b)=(v)+(n)-1,TRUE)
#define DcnTranslateCardAddress(v,m,p,n,a) (*(a)=(v),TRUE)
#define WddmIndexedObject(w,h,k) ((BC250_WDDM_OBJECT*)(h))
#define DcnScanoutMapping(...) FALSE
#define VramMapCpuRange(...) NULL
#define WddmCopyScanoutRows(...) FALSE
#define MmUnmapIoSpace(...) ((void)0)
#define ConnectorIsEnabled(d) FALSE
#define ConnectorOperationAcquire(d) ((void)0)
#define ConnectorOperationRelease(d) ((void)0)
static int locked,confirmed,maps,ends,cpuRows,unsafe,stage,failAt,frameCalls,rectCalls,sdmaCalls,accelerate;
enum { PowerDeviceD0, PowerDeviceD3 };
static volatile LONG Ps4Power=PowerDeviceD0;
static ULONGLONG scanned;
static struct {int CpuBlits,SdmaBlits,FlipSkips,FlipCopies;} Ps4Stats;
static UCHAR vram[4*4096];
#define DcnScanoutLock(d) (++locked)
#define DcnScanoutUnlock(d) (--locked)
static int flipSettled;
#define Ps4FlipSettled(d,card) flipSettled
#define LiverpoolFlipScanned() scanned
#define Ps4FrameCopyUnsafe() unsafe
#define WddmEndBlitSource(d,m,p) (++ends)
static void LiverpoolPresented(BC250_DEVICE* d){assert(!locked && !unsafe && d);++confirmed;}
static UCHAR* DcnBlitMap(BC250_DEVICE* d,PHYSICAL_ADDRESS a,SIZE_T n,ULONG protection){
    assert(locked && !unsafe && a.QuadPart+n<=sizeof(vram));++maps;return vram+a.QuadPart;
}
static void WddmCopyColorRow(UCHAR* dest,const UCHAR* source,SIZE_T n,BOOLEAN swap){
    assert(locked && !unsafe && n && source && dest);++cpuRows;
}
static int attempt(void){
    assert(locked && !unsafe);
    if(++stage==failAt){unsafe=1;return FALSE;}
    return TRUE;
}
#define LiverpoolFrameCopy(...) (++frameCalls,attempt())
#define LiverpoolRectCopy(...) (++rectCalls,attempt())
#include "ps4_blit.h"
BOOLEAN Ps4SdmaBlit(BC250_DEVICE* d,const PS4_BLIT_SURFACE* a,const PS4_BLIT_SURFACE* b,const PS4_BLIT_SURFACE* mirror,
                    const RECT* src,const RECT* dst,const RECT* damage,ULONG count,ULONG* rows){
    ++sdmaCalls;
    if(!accelerate)return FALSE;
    *rows=accelerate==2?0:16;
    return attempt();
}
#include "present-blit.inc"
static BC250_WDDM w;
static BC250_DEVICE d;
static BC250_WDDM_OBJECT ctx,src,dst;
static ULONGLONG list[12];
static RECT whole={0,0,16,16},small={1,1,3,4};
static DXGKARG_PRESENT present;
#include "ps4_scanout.h"
#define VOID void
#define BC250_PLANE_FORMAT_ABGR8888 1
#define WddmStopping(w) FALSE
#define KeQueryInterruptTime() 7
#define InterlockedCompareExchange(p,v,c) (*(p))
#define InterlockedCompareExchange64(p,v,c) (*(p))
#define ExReleaseRundownProtection(p) (++released)
#define WddmReportEngineFault(d,why,compute) (++faults)
static int released,faults,mutate,g_LvpFlipCopyBusy,g_LvpFlipCopies,g_LvpFlipCopySkips,g_LvpFlipCopyMaxMs,g_LvpFlipQueueMaxMs;
static LONGLONG g_LvpFlipCopyStamp,g_LvpFlipCopyLast;
static void Ps4PresentedPrimary(BC250_DEVICE* dev,BC250_WDDM* state,LONG sequence,LONGLONG card){
    assert(!locked && state==&w && state->PrimarySequence==sequence && state->PrimaryAddress.QuadPart==card);
    LiverpoolPresented(dev);
}
#undef DcnScanoutLock
static void DcnScanoutLock(BC250_DEVICE* dev){
    assert(!locked && dev==&d);++locked;
    if(mutate==1)w.PrimarySequence+=2; // same address, new owner
    if(mutate==2)d.FramebufferLength=64;
    if(mutate==3)d.Post.PhysicAddress.QuadPart=0;
    if(mutate==4)d.SourceVisible=0;
    if(mutate==5)Ps4Power=PowerDeviceD3;
}
#include "flip-worker.inc"
static void reset(void){
    assert(!locked);
    confirmed=maps=ends=cpuRows=unsafe=stage=failAt=frameCalls=rectCalls=sdmaCalls=scanned=accelerate=0;
    Ps4Power=PowerDeviceD0;
    w=(BC250_WDDM){.Calls={2},.BlitGate=1,.PrimaryAddress={8192}};
    d=(BC250_DEVICE){.Wddm=&w,.Started=1,.ModeActive=1,.SourceVisible=1,.Liverpool=1,.FullWddm=1,.VramEnabled=1,.Post={16,16,64,{12288}},
        .VramLength=sizeof(vram),.Framebuffer=vram+12288,.FramebufferLength=4096};
    ctx=(BC250_WDDM_OBJECT){.Device=&d,.AllocationListSize=3,.RootPhysical=4096};
    src.Allocation=dst.Allocation=(BC250_WDDM_ALLOCATION_PRIVATE){16,16,64,1,4096};
    list[4]=(ULONG_PTR)&src;list[5]=4096;list[8]=(ULONG_PTR)&dst;list[9]=8192;
    present=(DXGKARG_PRESENT){list,whole,whole,1,&whole};
}
int main(void){
    for(int path=0;path<3;++path)for(int fail=1;fail<=(path?2:1);++fail){
        reset();failAt=fail;accelerate=path==0;
        if(path==2)present.pDstSubRects=&small;
        assert(!WddmPresentBlit(&ctx,&present));
        assert(unsafe && !confirmed && !cpuRows && !w.Blits && !locked);
        assert(stage==fail && maps==(path?2:0) && ends==(path?1:0));
        assert(!WddmPresentBlit(&ctx,&present) && stage==fail && maps==(path?2:0));
    }
    reset();accelerate=1;
    assert(WddmPresentBlit(&ctx,&present) && confirmed==1 && !maps && !cpuRows);
    reset();accelerate=2;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && !maps && !cpuRows);
    reset();accelerate=1;w.PrimaryAddress.QuadPart=0;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && !maps);
    reset();w.BlitGate=0;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && !maps);
    reset();scanned=4096;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && frameCalls==1);
    reset();
    assert(WddmPresentBlit(&ctx,&present) && confirmed==1 && frameCalls==2);
    reset();present.pDstSubRects=&small;
    assert(WddmPresentBlit(&ctx,&present) && confirmed==1 && rectCalls==2);
    reset();src.Allocation.Format=2;
    assert(WddmPresentBlit(&ctx,&present) && confirmed==1 && cpuRows==32);
    reset();src.Allocation.Format=2;d.Post.Height=0;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && cpuRows==16);
    reset();list[8]=0;src.Allocation.Format=2;
    assert(WddmPresentBlit(&ctx,&present) && confirmed==1 && cpuRows==16);
    reset();mutate=0;d.SourceVisible=0;released=0;
    WddmLiverpoolFlipCopyWork(&d);
    assert(released==1 && !rectCalls && !confirmed && "Hidden worker must not repopulate the firmware surface");
    reset();d.SourceVisible=0;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && frameCalls==1);
    reset();d.SourceVisible=0;present.pDstSubRects=&small;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && rectCalls==1);
    reset();d.SourceVisible=0;src.Allocation.Format=2;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && cpuRows==16);
    reset();d.SourceVisible=0;src.Allocation.Format=2;list[8]=0;
    assert(WddmPresentBlit(&ctx,&present) && !confirmed && !cpuRows && !maps);
    reset();mutate=0;Ps4Power=PowerDeviceD3;released=0;
    WddmLiverpoolFlipCopyWork(&d);assert(released==1 && !rectCalls && !confirmed);
    for(mutate=0;mutate<6;++mutate){
        reset();released=0;
        WddmLiverpoolFlipCopyWork(&d);
        assert(!locked && released==1 && !faults && rectCalls==!mutate && confirmed==!mutate);
    }
    reset();mutate=0;scanned=w.PrimaryAddress.QuadPart;
    WddmLiverpoolFlipCopyWork(&d);assert(!confirmed && !rectCalls);
    flipSettled=1;WddmLiverpoolFlipCopyWork(&d);assert(confirmed==1 && !rectCalls);
    reset();mutate=0;failAt=1;
    WddmLiverpoolFlipCopyWork(&d);
    assert(!locked && faults==1 && !confirmed && unsafe && rectCalls==1);
    scanned=w.PrimaryAddress.QuadPart;
    WddmLiverpoolFlipCopyWork(&d);
    assert(!locked && faults==1 && !confirmed && rectCalls==1);
    puts("PASS flip worker revalidates the primary and POST mapping after lock contention, reports lost fences once");
    puts("PASS generated Present refuses CPU fallback after SDMA timeout and confirms only visible rows");
    return 0;
}
