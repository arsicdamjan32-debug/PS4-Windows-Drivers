// SPDX-License-Identifier: MIT
// Exercise the two generated SDMA1 callers. Model a previous owner closing
// the path between the unlocked check and this caller acquiring the mutex.
#include <assert.h>
#include <stdio.h>
typedef unsigned long ULONG;
typedef long LONG;
typedef unsigned long long ULONGLONG;
typedef int BOOLEAN;
typedef struct {
    void* Mmio;
    int SdmaRunning, PagingStarted;
    ULONGLONG VramMcBase, VramLength;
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
#define LvpEmitSdmaCopy(...) 7u
#define LvpEmitSdmaCopyRect32(...) 9u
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
    *waited=1; ++submitted; return TRUE;
}
#include "frame-copy.inc"
#define ExInitializeFastMutex(m) (*(m)=0)
static void startCopy(LVP_HW* hw) {
#include "frame-reset.inc"
}

int main(void){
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
    return 0;
}
