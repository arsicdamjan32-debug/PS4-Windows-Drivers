// SPDX-License-Identifier: MIT
// No actual register writes. Drive the generated adapter recovery functions
// with independent node-0, SDMA0 paging and SDMA1 presentation failures.
#include <assert.h>
#include <stdio.h>
#include <stdint.h>
#define _In_
#define _Inout_
#define TRUE 1
#define FALSE 0
#define NT_SUCCESS(s) ((s)>=0)
#define RTL_NUMBER_OF(a) (sizeof(a)/sizeof(*(a)))
#define LvpRead(...) 0
#define LvpWrite(...) (++writes)
#define GuardLog(...) ((void)0)
#define InterlockedIncrement(v) (++*(v))
#define InterlockedExchange(v,n) exchange(v,n)
#define InterlockedCompareExchange(v,n,o) (*(v))
#define KeMemoryBarrier() ((void)0)
#define KeAcquireSpinLock(p,i) (assert(!*(p)),*(p)=1)
#define KeReleaseSpinLock(p,i) (assert(*(p)),*(p)=0)
#define ExAcquireFastMutex(p) (assert(!*(p)),*(p)=1)
#define ExReleaseFastMutex(p) (assert(*(p)),*(p)=0)
#define BC250_PAGING_FENCE_SLOT 0
typedef unsigned int UINT;
typedef int KIRQL,BOOLEAN,NTSTATUS;
typedef uint32_t u32,ULONG;
typedef int32_t LONG;
typedef struct {struct {struct {u32* cpu;} fence_mem;} sdma;} TEST_PAGING;
typedef struct {void* Liverpool;TEST_PAGING* PagingDevicePtr;LONG PagingSubmitInFlight;ULONG PagingSubmitSeq;} BC250_GFX;
typedef struct {
    void* Mmio;
    BOOLEAN PagingStarted,SdmaRunning,Node0Ready,CopyOnSdma;
    struct {void* Va;} Node0Fence;
    ULONG Node0Seq,CopyVmidRoot[3],CopyVmidSeq[3],CopyCount,CopyHead,Node0Root,Node0Resets;
    int CopyLock;
} LVP_HW;
typedef struct {LVP_HW* hw;BC250_GFX* gfx;} BC250_DEVICE;
#define Hw(d) ((d)->hw)
#define bc250_fence_reached(a,b) ((LONG)((a)-(b))>=0)
#define bc250_sdma_fence_read(p,i) (*(p)->sdma.fence_mem.cpu)
static int g_FrameCopyMutex,writes,refs,resumes,sdmaStatus,gfxStatus;
static LONG g_FrameCopyClosed,g_FrameCopyUnresolved;
static LONG exchange(LONG* v,LONG n){LONG old=*v;*v=n;return old;}
static BC250_GFX* GfxAccessAcquire(BC250_DEVICE* d){if(d->gfx)++refs;return d->gfx;}
static void GfxAccessRelease(BC250_DEVICE* d){assert(d->gfx && refs==1);--refs;}
static NTSTATUS LvpSdmaResume(LVP_HW* hw){
    assert(g_FrameCopyClosed && !g_FrameCopyMutex && !hw->CopyLock && !hw->CopyCount && !hw->CopyHead);
    ++resumes;hw->SdmaRunning=!sdmaStatus;return sdmaStatus;
}
#define LvpGfxRestart(hw) gfxStatus
#include "recover.inc"
int main(void){
    ULONG node=4,paging=1;
    TEST_PAGING p={{{&paging}}};
    LVP_HW hw={.Mmio=&hw,.PagingStarted=1,.SdmaRunning=1,.Node0Ready=1,.CopyOnSdma=1,
        .Node0Fence={&node},.Node0Seq=6,.Node0Root=4096};
    BC250_GFX gfx={&hw,&p,0,2};
    BC250_DEVICE d={&hw,&gfx};
    assert(GfxLiverpoolPagingRecover(&d) && !resumes && !refs && !writes && paging==1);
    // The newest submission is GFX. The preceding SDMA job is still live.
    hw.CopyVmidRoot[1]=4096;hw.CopyVmidSeq[1]=5;hw.CopyCount=2;hw.CopyHead=3;
    assert(GfxLiverpoolPagingRecover(&d) && resumes==1 && !refs && writes==2 && !g_FrameCopyClosed);
    assert(!hw.CopyCount && !hw.CopyHead && paging==1 && node==4);
    gfxStatus=-1;
    assert(!LiverpoolNode0Recover(&d) && node==4 && hw.Node0Root==4096 && writes==2);
    gfxStatus=0;
    assert(LiverpoolNode0Recover(&d) && node==6 && !hw.Node0Root && writes==4);
    // Frame-only timeout. A successful adapter reset permits CPU access,
    // keeping the timed-out engine quarantined for the rest of the start.
    g_FrameCopyUnresolved=g_FrameCopyClosed=1;
    assert(GfxLiverpoolPagingRecover(&d) && resumes==2 && !refs && !Ps4FrameCopyUnsafe() && g_FrameCopyClosed);
    assert(GfxLiverpoolPagingRecover(&d) && resumes==2 && paging==1);
    // A failed simultaneous paging + presentation reset advances no fences.
    g_FrameCopyUnresolved=1;gfx.PagingSubmitInFlight=1;sdmaStatus=-1;
    assert(!GfxLiverpoolPagingRecover(&d) && resumes==3 && !refs && paging==1 && Ps4FrameCopyUnsafe());
    sdmaStatus=0;
    assert(GfxLiverpoolPagingRecover(&d) && resumes==4 && !refs && paging==2 && !Ps4FrameCopyUnsafe());
    d.gfx=NULL;
    assert(!GfxLiverpoolPagingRecover(&d) && !refs);
    puts("PASS generated adapter reset isolates paging, node-0, lost frame and failed restart fences");
    return 0;
}
