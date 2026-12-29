// SPDX-License-Identifier: MIT
// Exercise WDDM's actual held-submit loop and the generated node-0 dispatch
// through its engine choice. Stub the hardware and the time budget only.
#include <assert.h>
#include <stdio.h>
#define _Inout_
#define _In_
#define _In_z_
#define _Out_
#define _In_opt_
#define _Out_opt_
#define FALSE 0
#define TRUE 1
#define STATUS_SUCCESS 0
#define STATUS_DEVICE_NOT_READY (-1)
#define STATUS_DEVICE_BUSY (-2)
#define STATUS_INVALID_PARAMETER (-3)
#define STATUS_GFX 1
#define LVP_VM_VA_BITS 36 /* liverpool.h, 15 root bits + 9 leaf bits + 12 page bits */
typedef int BOOLEAN,NTSTATUS,BC250_WDDM,BC250_WDDM_HOLD,BC250_WDDM_OBJECT,BC250_GFX_SUBMIT_IDENTITY;
typedef unsigned long ULONG;
typedef unsigned int UINT;
typedef unsigned long long ULONGLONG;
typedef struct { int Node0Ready,GfxRunning,CopyOnSdma,SdmaRunning; } BC250_DEVICE;
typedef BC250_DEVICE LVP_HW;
#define Hw(d) (d)
#include "ps4_sdma.h"
static int attempts,busy,waits,reports,g_FrameCopyClosed,unresolved;
BOOLEAN Ps4FrameCopyUnsafe(void){return unresolved;}
static NTSTATUS Node0SubmitCopy(LVP_HW* hw,ULONGLONG root,ULONGLONG va,ULONG bytes,ULONG* seq){
    assert(hw && root==4096 && va==8192 && bytes==64 && !*seq);
    ++attempts;
    if(busy){--busy;return STATUS_DEVICE_BUSY;}
    *seq=42;return STATUS_SUCCESS;
}
#include "node0-route.inc"
static BOOLEAN WddmSubmitHardware(BC250_DEVICE* d,BC250_WDDM* w,const BC250_WDDM_OBJECT* c,
    ULONGLONG va,ULONG size,UINT fence,UINT node,ULONGLONG hip,ULONG words){
    ULONG seq=0;
    assert(w && c && fence==9 && !node && !hip && words==16);
    NTSTATUS s=Ps4Node0Submit(d,4096,va,size,&seq,words);
    assert(s==STATUS_DEVICE_BUSY || (s==STATUS_SUCCESS && seq==42));
    return s==STATUS_SUCCESS;
}
#define WddmHoldBegin(d,h) ((void)0)
#define WddmHoldReport(w,h,f,l) (++reports)
#define GfxSubmitReady(d) TRUE
#define GfxSubmitBusy(d) TRUE
#define WddmHoldWait(d,w,h) (waits++==0)
// Another context can reuse the exact same virtual address and page-table root
// for a GFX submission between SDMA retries. It must never inherit their route.
static void WddmGpuFence(BC250_DEVICE* d){
    ULONG seq=0;
    assert(Ps4Node0Submit(d,4096,8192,4096,&seq,0)==STATUS_GFX);
}
#include "submit-retry.inc"
int main(void){
    BC250_DEVICE d={1,1,1,1};
    BC250_WDDM w=0;BC250_WDDM_OBJECT c=0;
    ULONG words=99,seq;
    assert(Ps4PresentWords(1,8196,4096,&words) && !words);
    assert(!Ps4PresentWords(2,8192,4096,&words));
    assert(!Ps4PresentWords(2|(9u<<8),8192,4096,&words));
    assert(!Ps4PresentWords(2|(16u<<8),8192,32,&words));
    assert(!Ps4PresentWords(2|(16u<<8),8196,4096,&words));
    assert(!Ps4PresentWords(3,8192,4096,&words));
    assert(Ps4PresentWords(2|(16u<<8),8192,4096,&words) && words==16);
    for(int n=0;n<=3;++n){
        attempts=waits=reports=0;busy=n;
        assert(WddmSubmitHeldHardware(&d,&w,&c,8192,4096,9,0,"present",words)==(n<3));
        assert(attempts==(n<3?n+1:3) && reports==1);
    }
    d.CopyOnSdma=0;
    assert(Ps4Node0Submit(&d,4096,8192,4096,&seq,words)==STATUS_DEVICE_NOT_READY);
    d.CopyOnSdma=1;g_FrameCopyClosed=1;
    assert(Ps4Node0Submit(&d,4096,8192,4096,&seq,words)==STATUS_DEVICE_NOT_READY);
    unresolved=1;
    assert(Ps4Node0Submit(&d,4096,8192,4096,&seq,0)==STATUS_DEVICE_NOT_READY);
    unresolved=0;
    assert(Ps4Node0Submit(&d,4096,8192,4096,&seq,0)==STATUS_GFX);
    g_FrameCopyClosed=0;
    {
        const ULONGLONG limit=1ull<<LVP_VM_VA_BITS;
        const ULONG largest=0xFFFFFu*4u;
        // Check the entire declared IB before choosing GFX or SDMA. A valid
        // starting address alone must not let the command stream cross 64 GiB.
        assert(Ps4Node0Submit(&d,4096,limit-4,8,&seq,0)==STATUS_INVALID_PARAMETER && !seq);
        assert(Ps4Node0Submit(&d,4096,0,32,&seq,0)==STATUS_INVALID_PARAMETER && !seq);
        assert(Ps4Node0Submit(&d,4096,limit,4,&seq,0)==STATUS_INVALID_PARAMETER && !seq);
        assert(Ps4Node0Submit(&d,4096,limit-32,64,&seq,0)==STATUS_INVALID_PARAMETER && !seq);
        assert(Ps4Node0Submit(&d,4096,limit-largest+4,largest,&seq,0)==STATUS_INVALID_PARAMETER && !seq);
        assert(Ps4Node0Submit(&d,4096,8192,0,&seq,0)==STATUS_INVALID_PARAMETER && !seq);
        assert(Ps4Node0Submit(&d,4096,8192,largest+4,&seq,0)==STATUS_INVALID_PARAMETER && !seq);
        assert(Ps4Node0Submit(&d,4096,limit-4,4,&seq,0)==STATUS_GFX);
        assert(Ps4Node0Submit(&d,4096,limit-32,32,&seq,0)==STATUS_GFX);
        assert(Ps4Node0Submit(&d,4096,limit-largest,largest,&seq,0)==STATUS_GFX);
        assert(Ps4Node0Submit(&d,4096,8192,largest,&seq,0)==STATUS_GFX);
    }
    assert(Ps4Node0Submit(&d,4096,8196,4096,&seq,words)==STATUS_INVALID_PARAMETER);
    assert(Ps4Node0Submit(&d,4096,8192,32,&seq,words)==STATUS_INVALID_PARAMETER);
    assert(Ps4Node0Submit(&d,4096,(1ull<<LVP_VM_VA_BITS)-32,4096,&seq,words)==STATUS_INVALID_PARAMETER);
    puts("PASS SDMA IB lengths, GFX full VA range and exact limits, VA alignment, busy/terminal retries, GFX interleaving and closure");
    return 0;
}
