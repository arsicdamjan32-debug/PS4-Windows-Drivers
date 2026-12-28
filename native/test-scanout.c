// SPDX-License-Identifier: MIT
// Exercise the generated flip routines against simulated registers only.
#include <assert.h>
#include <stdio.h>
#include <stdint.h>
#include "liverpool_pure.h"
typedef LVP_U32 ULONG;
typedef long LONG;
typedef long long LONG64;
typedef unsigned long long ULONGLONG;
typedef int BOOLEAN;
typedef struct { void *Mmio; } LVP_HW;
typedef LVP_HW BC250_DEVICE;
#define _In_
#define _Inout_
#define FALSE 0
#define TRUE 1
#define Hw(d) (d)
#define GuardLog(...) ((void)0)
#define InterlockedIncrement(p) (++*(p))
#define InterlockedIncrement64(p) (++*(p))
static LONG InterlockedExchange(volatile LONG *v,LONG n){LONG old=*v;*v=n;return old;}
static LONG64 InterlockedExchange64(volatile LONG64 *v,LONG64 n){LONG64 old=*v;*v=n;return old;}
static LONG InterlockedCompareExchange(volatile LONG *v,LONG n,LONG expected){LONG old=*v;if(old==expected)*v=n;return old;}
static LONG64 InterlockedCompareExchange64(volatile LONG64 *v,LONG64 n,LONG64 expected){LONG64 old=*v;if(old==expected)*v=n;return old;}
static struct {LONG64 PageFlips;} Ps4Stats;
static int g_LiverpoolPageFlip=1, nested, writes;
static ULONG regs[0x2000];
static ULONG LvpRead(LVP_HW *hw,ULONG n);
static void LvpWrite(LVP_HW *hw,ULONG n,ULONG v){assert(hw->Mmio && n<0x2000);regs[n]=v;writes++;}
#include "ps4_scanout.h"
#include "scan-flip.inc"
static ULONG LvpRead(LVP_HW *hw,ULONG n){
    assert(hw->Mmio && n<0x2000);
    if(nested){
        nested=0;
        int count=writes;
        assert(!LiverpoolFlipTo(hw,0x14000,FALSE));
        LiverpoolFlipToFirmware(hw);
        assert(writes==count && LiverpoolFlipScanned()==0);
    }
    return regs[n];
}
int main(void){
    // Tight, padded, one byte short, overlapping active rows, wrap and mismatch.
    const ULONGLONG base=0x100000000ull,src=base+0x1000000;
    const ULONG bytes=7680*1080;
    assert(Ps4ScanoutPath(base,1ull<<30,base,base,bytes,1920,1080,7680,7680,0)==Ps4ScanDirect);
    assert(!Ps4ScanoutPath(base,1ull<<30,base,base,bytes,1920,1080,8192,7680,0));
    assert(!Ps4ScanoutPath(base,1ull<<30,base,base,bytes,1920,1080,7680,7680,1));
    assert(!Ps4ScanoutPath(base,1ull<<30,src,base,bytes-1,1920,1080,8192,7680,0));
    assert(!Ps4ScanoutPath(base,1ull<<30,base+4096,base,bytes,1920,1080,8192,7680,0));
    assert(!Ps4ScanoutPath(base,1ull<<30,base,base+4096,bytes,1920,1080,8192,7680,0));
    assert(!Ps4ScanoutPath(base,1ull<<30,base-4,base,bytes,1920,1080,7680,7680,0));
    assert(!Ps4ScanoutPath(base,UINT64_MAX,src,base,bytes,1920,1080,7680,7680,0));
    for(ULONG pad=0;pad<=4096;pad+=4){
        ULONG pitch=7680+pad;
        ULONGLONG end=src-base+bytes+1079*pad;
        assert(Ps4ScanoutPath(base,end,src,base,bytes,1920,1080,pitch,7680,0)==Ps4ScanCopy);
        assert(!Ps4ScanoutPath(base,end-1,src,base,bytes,1920,1080,pitch,7680,0));
        assert(Ps4ScanoutPath(base,end,base,src,bytes+1079*pad,1920,1080,7680,pitch,0)==Ps4ScanCopy);
    }
    LVP_HW hw={regs};
    Ps4ResetFlipCache();
    regs[LVP_mmGRPH_UPDATE]=LVP_GRPH_UPDATE_LOCK;
    assert(!LiverpoolFlipTo(&hw,0x12000,FALSE) && !writes);
    regs[LVP_mmGRPH_UPDATE]=0;
    assert(!LiverpoolFlipTo(&hw,0x12000,FALSE) && !writes);
    for(ULONG cycle=0;cycle<10000;cycle++){
        Ps4ResetFlipCache();
        assert(!LiverpoolFlipScanned() && !LiverpoolFlipCount());
        assert(!LiverpoolFlipTo(&hw,0,FALSE) && !LiverpoolFlipTo(&hw,0x12004,FALSE));
        assert(!LiverpoolFlipTo(&hw,1ull<<40,TRUE));
        regs[LVP_mmGRPH_UPDATE]=0;
        regs[LVP_mmGRPH_PRIMARY_SURFACE_ADDRESS]=0x8000000+cycle*4096;
        regs[LVP_mmGRPH_PRIMARY_SURFACE_ADDRESS_HIGH]=cycle%3;
        regs[LVP_mmGRPH_SWAP_CNTL]=0x10000000;
        nested=1;
        assert(LiverpoolFlipTo(&hw,0x12000,TRUE) && !nested);
        assert(LiverpoolFlipCount()==1 && LiverpoolFlipScanned()==0x12000);
        int count=writes;
        assert(LiverpoolFlipTo(&hw,0x12000,TRUE) && count==writes);
        regs[LVP_mmGRPH_UPDATE]=LVP_GRPH_SURFACE_UPDATE_PENDING;
        for(int n=0;n<7;n++)assert(LiverpoolFlipPending(&hw,0x12000));
        assert(!LiverpoolFlipPending(&hw,0x12000));
        // The eighth scheduler ask may proceed, but a stuck flip must not
        // contribute to the one-shot desktop confirmation.
        assert(!Ps4FlipSettled(&hw,0x12000));
        regs[LVP_mmGRPH_UPDATE]=0xffffffffu;
        assert(!Ps4FlipSettled(&hw,0x12000));
        regs[LVP_mmGRPH_UPDATE]=0;
        assert(!Ps4FlipSettled(&hw,0x13000));
        assert(Ps4FlipSettled(&hw,0x12000));
        regs[LVP_mmGRPH_UPDATE]=LVP_GRPH_SURFACE_UPDATE_PENDING;
        assert(LiverpoolFlipTo(&hw,0x13000,FALSE));
        assert(LiverpoolFlipPending(&hw,0x13000));
        LiverpoolFlipToFirmware(&hw);
        assert(!LiverpoolFlipScanned() && regs[LVP_mmGRPH_PRIMARY_SURFACE_ADDRESS]==0x8000000+cycle*4096);
        assert(regs[LVP_mmGRPH_PRIMARY_SURFACE_ADDRESS_HIGH]==cycle%3 && regs[LVP_mmGRPH_SWAP_CNTL]==0x10000000);
    }
    assert(Ps4Stats.PageFlips==20000);
    puts("PASS 10000 flip restarts, competing capture, firmware restore, pending guard and 1025 SDMA pitches");
}
