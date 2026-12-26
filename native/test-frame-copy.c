// SPDX-License-Identifier: MIT
// Exercise the two generated SDMA1 callers. Model a previous owner closing
// the path between the unlocked check and this caller acquiring the mutex.
#include <assert.h>
#include <stdio.h>
typedef unsigned long ULONG;
typedef long LONG;
typedef unsigned long long ULONGLONG;
typedef int BOOLEAN;
typedef struct { void* Mmio; int SdmaRunning; } LVP_HW;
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

int main(void){
    BC250_DEVICE device={&device,1};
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
