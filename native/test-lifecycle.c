// SPDX-License-Identifier: MIT
// The functions in lifecycle.inc come directly from the generated Windows drivers.
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "liverpool_pure.h"
#define _Inout_
#define _In_
#define TRUE 1
#define FALSE 0
#define RTL_NUMBER_OF(a) (sizeof(a)/sizeof((a)[0]))
#define LVP_IH_RING_BYTES 65536u
#define BC250_WDDM_VSYNC_MS 16
#define BC250_WDDM_VSYNC_HZ 60
#define LIVERPOOL_CONFIRM_SECONDS 60u
#define LIVERPOOL_CONFIRM_PRESENTS 32u
typedef int KIRQL, LONG;
typedef unsigned ULONG;
typedef unsigned long long ULONGLONG;
typedef long long LONGLONG;
typedef struct { LONGLONG QuadPart; } LARGE_INTEGER;
typedef struct {
    struct {void *Va;} Ih;
    volatile ULONG *IhWptr;
    ULONG IhRptr, IhSourceData[64];
    int IhLock,IhEnabled,IhOverflows,IhEntries,IhLastSource,IhSource[64];
    int IhVUpdate,IhUvdTrap,IhEop,IhSdmaTrap,IhOther;
} LVP_HW;
static ULONG reads, writes, entries[16384];
static volatile LONG g_Ps4IhInvalid;
#define KeAcquireSpinLock(l,q) do {assert(!*(l));*(l)=1;*(q)=1;}while(0)
#define KeReleaseSpinLock(l,q) do {assert(*(l) && (q));*(l)=0;}while(0)
static LONG compare(volatile LONG* p,LONG n,LONG c){LONG old=*p;if(old==c)*p=n;return old;}
#define InterlockedCompareExchange(p,n,c) compare(p,n,c)
#define InterlockedCompareExchange64(p,n,c) (*(p))
#define InterlockedIncrement(p) (++*(p))
#define InterlockedExchange(p,v) (*(p)=(v))
#define LvpRead(h,r) (reads++,0u)
#define LvpWrite(h,r,v) do { (void)(v);writes++; }while(0)
typedef int BOOLEAN;
typedef long long LONG64;
typedef struct { void* Ps4VsyncTimer; int VSyncTimer, VSyncDpc, VSyncArmed, Stopping; LONG PrimarySequence; LARGE_INTEGER PrimaryAddress; } BC250_WDDM;
typedef struct { BC250_WDDM *Wddm; int Liverpool, FullWddm, Started, ModeActive, SourceVisible; } BC250_DEVICE;
enum { PowerDeviceD0, PowerDeviceD1, PowerDeviceD2, PowerDeviceD3 };
static volatile LONG Ps4Power=PowerDeviceD0;
static LONG g_LvpTickBusy;
static LONG64 g_LvpVBlankLast;
static LONG g_LvpVBlankTicks;
#define LVP_VBLANK_STALE_100NS 1000000ll
static ULONGLONG clock100ns=10000000ull;
#define KeQueryInterruptTime() clock100ns
#define LVP_FLIP_COPY_REFRESH_MS 250ull
#define InterlockedExchange64(p,v) (*(p)=(v))
#define LiverpoolFlipScanned() 0ull
#define LiverpoolFlipToFirmware(d) ((void)0)
#define ExAcquireRundownProtection(ref) 1
#define ExInitializeWorkItem(item,fn,ctx) ((void)0)
#define ExQueueWorkItem(item,queue) (++queued)
static LONG g_LvpFlipCopyBusy;
static LONG64 g_LvpFlipCopyStamp,g_LvpFlipCopyLast;
static int queued;
#define WddmStopping(w) ((w)->Stopping)
static int confirmed;
#define LiverpoolPresented(d) (++confirmed)
static int active;
static void ExSetTimer(void* timer,LONGLONG due,LONGLONG period,void* p){
    assert(timer && !p && due==-166667 && period==166667);active=2;
}
static void ExCancelTimer(void* timer,void* p){assert(timer && !p);active=0;}
static void KeSetTimerEx(int* timer,LARGE_INTEGER due,int period,int* dpc){
    assert(timer && dpc && due.QuadPart==-160000 && period==16);active=1;
}
static void KeCancelTimer(int* timer){assert(timer);active=0;}
static int hardwareTicks, powerDuringHardwareTick=-1;
static void WddmVSyncDpcTick(void* dpc,void* context,void* arg1,void* arg2){
    assert(!dpc && context && !arg1 && !arg2 && g_LvpTickBusy);
    ++hardwareTicks;
    if(powerDuringHardwareTick>=0)Ps4Power=powerDuringHardwareTick;
}
#include "lifecycle.inc"
int main(void){
    ULONG wptr=0;assert(!confirmed);
    LVP_HW h={0};h.Ih.Va=entries;h.IhWptr=&wptr;h.IhEnabled=1;
    for(unsigned raw=0;raw<65536;raw++){
        if(!(raw&14u))continue;
        wptr=raw;LvpIhDrain(&h);
        assert(!h.IhLock && !h.IhRptr && !h.IhEntries && !writes && !reads);
    }
    assert(g_Ps4IhInvalid==57344);
    wptr=0x10000u;LvpIhDrain(&h);assert(!writes);
    h.IhRptr=3;wptr=16;LvpIhDrain(&h);assert(!writes && h.IhRptr==3);
    h.IhRptr=65520;entries[16380]=7;entries[0]=181;LvpIhDrain(&h);
    assert(h.IhEntries==2 && h.IhVUpdate==1 && h.IhEop==1 && h.IhRptr==16 && writes==2);
    wptr=1;LvpIhDrain(&h);assert(h.IhEntries==2+4095 && h.IhRptr==0 && h.IhOverflows==1);
    h.IhWptr=NULL;LvpIhDrain(&h);assert(!h.IhLock);
    BC250_WDDM w={0};LARGE_INTEGER due={-160000};
    for(int i=0;i<2;i++){
        w.Ps4VsyncTimer=i?&w:NULL;
        for(int n=0;n<50;n++){
            Ps4SetVsyncTimer(&w,due);assert(active==i+1);
            Ps4CancelVsyncTimer(&w);Ps4CancelVsyncTimer(&w);assert(!active);
        }
    }
    BC250_DEVICE d={&w,1,1,1,1,1};
    assert(!queued && !g_LvpFlipCopyStamp && !g_LvpFlipCopyLast && !g_LvpFlipCopyBusy);
    assert(!Ps4TryTimerTick(&d) && !g_LvpTickBusy);
    w.VSyncArmed=1;w.Stopping=1;
    assert(!Ps4TryTimerTick(&d) && !g_LvpTickBusy);
    w.Stopping=0;g_LvpVBlankLast=9000001;
    assert(!Ps4TryTimerTick(&d) && !g_LvpTickBusy);
    g_LvpVBlankLast=9000000;
    assert(Ps4TryTimerTick(&d) && g_LvpTickBusy);
    assert(!Ps4TryTimerTick(&d) && g_LvpTickBusy);
    g_LvpTickBusy=0;d.Wddm=NULL;assert(!Ps4TryTimerTick(&d) && !g_LvpTickBusy);d.Wddm=&w;
    // Exercise the actual hardware callback independently of the timer gate.
    // A powered-down source cannot notify or inspect flip hardware.
    for(int power=PowerDeviceD3;power>=PowerDeviceD1;--power){
        Ps4Power=power;
        WddmLiverpoolVBlank(&d);
        assert(!hardwareTicks && !g_LvpVBlankTicks && !g_LvpTickBusy &&
               "Hardware VBlank must stop outside D0");
        g_LvpTickBusy=1;
        WddmLiverpoolVBlank(&d);
        assert(!hardwareTicks && g_LvpTickBusy && "Do not release another tick owner's claim");
        g_LvpTickBusy=0;
    }
    Ps4Power=PowerDeviceD0;
    d.SourceVisible=0;
    WddmLiverpoolVBlank(&d);
    assert(hardwareTicks==1 && g_LvpVBlankTicks==1 && !g_LvpTickBusy &&
           "Hidden D0 sources retain requested VSync");
    g_LvpTickBusy=1;WddmLiverpoolVBlank(&d);
    assert(hardwareTicks==1 && g_LvpTickBusy);g_LvpTickBusy=0;
    w.VSyncArmed=0;WddmLiverpoolVBlank(&d);assert(hardwareTicks==1 && !g_LvpTickBusy);
    w.VSyncArmed=1;d.FullWddm=0;WddmLiverpoolVBlank(&d);assert(hardwareTicks==1 && !g_LvpTickBusy);
    d.FullWddm=1;d.Wddm=NULL;WddmLiverpoolVBlank(&d);assert(hardwareTicks==1 && !g_LvpTickBusy);d.Wddm=&w;
    powerDuringHardwareTick=PowerDeviceD3;WddmLiverpoolVBlank(&d);
    assert(hardwareTicks==2 && g_LvpVBlankTicks==2 && !g_LvpTickBusy && Ps4Power==PowerDeviceD3);
    powerDuringHardwareTick=-1;Ps4Power=PowerDeviceD0;
    WddmLiverpoolVBlank(&d);assert(hardwareTicks==3 && !g_LvpTickBusy);
    d.SourceVisible=1;g_LvpVBlankLast=9000000;
    puts("PASS hardware VBlank D1/D2/D3 refusal, hidden D0 VSync, competing ownership and release after power change");
#ifdef CHECK_PRIMARY
    w.PrimaryAddress.QuadPart=4096;w.PrimarySequence=2;
    // Hiding the source preserves VSync while preventing new scanout copies.
    d.SourceVisible=0;
    assert(Ps4TryTimerTick(&d));g_LvpTickBusy=0;
    WddmLiverpoolFlipKick(&d,&w);
    assert(!queued && !g_LvpFlipCopyBusy && "Hidden source must stay black");
    d.SourceVisible=1;d.ModeActive=0;
    WddmLiverpoolFlipKick(&d,&w);assert(!queued);
    d.ModeActive=1;d.Started=0;
    WddmLiverpoolFlipKick(&d,&w);assert(!queued);d.Started=1;
    for(int power=PowerDeviceD1;power<=PowerDeviceD3;++power){
        Ps4Power=power;
        assert(!Ps4TryTimerTick(&d) && !g_LvpTickBusy);
        WddmLiverpoolFlipKick(&d,&w);assert(!queued && !g_LvpFlipCopyBusy);
    }
    Ps4Power=PowerDeviceD0;
    Ps4LastPrimarySequence=-1;
    Ps4PresentedPrimary(&d,&w,1,4096);Ps4PresentedPrimary(&d,&w,2,8192);Ps4PresentedPrimary(&d,&w,4,4096);
    assert(!confirmed);
    for(int n=0;n<256;n++)Ps4PresentedPrimary(&d,&w,2,4096);
    assert(confirmed==1);
    // New ownership of the same physical surface is a new frame. Throttle
    // only redundant refreshes of an already serviced generation.
    g_LvpFlipCopyLast=4096;g_LvpFlipCopyStamp=clock100ns;
    clock100ns+=166667;WddmLiverpoolFlipKick(&d,&w);assert(!queued);
    w.PrimarySequence=4;WddmLiverpoolFlipKick(&d,&w);
    assert(queued==1 && "New primary at same address must not wait 250 ms");
    WddmLiverpoolFlipKick(&d,&w);assert(queued==1 && g_LvpFlipCopyBusy);
    g_LvpFlipCopyBusy=0;
    w.PrimarySequence=4;w.Stopping=1;Ps4PresentedPrimary(&d,&w,4,4096);assert(confirmed==1);
    w.Stopping=0;Ps4PresentedPrimary(&d,&w,4,4096);assert(confirmed==2);
    clock100ns+=2499999;WddmLiverpoolFlipKick(&d,&w);assert(queued==1);
    clock100ns++;WddmLiverpoolFlipKick(&d,&w);assert(queued==2);
    g_LvpFlipCopyBusy=0;w.PrimarySequence=5;WddmLiverpoolFlipKick(&d,&w);assert(queued==2);
    for(int i=0;i<3600;i++){
        clock100ns+=166667;w.PrimarySequence=6+2*i;WddmLiverpoolFlipKick(&d,&w);
        assert(queued==i+3);Ps4PresentedPrimary(&d,&w,w.PrimarySequence,4096);g_LvpFlipCopyBusy=0;
    }
    assert(confirmed==3602);
    puts("PASS 3600 same-address primary generations, idle refresh limit, odd writer and busy guards");
#endif
    assert(!Ps4MayConfirm(31,1200000000ull));
    assert(!Ps4MayConfirm(32,599999999ull));
    assert(Ps4MayConfirm(32,600000000ull));
    puts("PASS bounded IH drain, malformed and wrapped pointers, VSync rearm and confirmation gates");
    return 0;
}
