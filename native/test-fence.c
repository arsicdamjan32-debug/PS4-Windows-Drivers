// SPDX-License-Identifier: MIT
// Compile the actual SDMA1 wait against a deterministic interrupt/clock model.
#include <assert.h>
#include <stdio.h>
#include <limits.h>
typedef int BOOLEAN,KEVENT;
typedef long LONG;
typedef unsigned long ULONG;
typedef long long LONG64,LONGLONG;
typedef unsigned long long ULONGLONG;
typedef struct { LONGLONG QuadPart; } LARGE_INTEGER;
#define TRUE 1
#define FALSE 0
#define _IRQL_requires_(x)
#define _IRQL_requires_max_(x)
#define KeInitializeEvent(p,t,v) (*(p)=(v))
#define KeSetEvent(p,b,w) (*(p)=1)
#define InterlockedExchange(p,v) (*(p)=(v))
#define InterlockedExchange64(p,v) (*(p)=(v))
#define InterlockedIncrement64(p) (++*(p))
#define InterlockedAdd64(p,v) (*(p)+=(v))
#define KeMemoryBarrier() (++barriers)
#define KeQueryInterruptTimePrecise(q) (*(q)=timeUs*10ull,stopped?0:*(q))
#define KeStallExecutionProcessor(u) advanceClock(u)
#define KeClearEvent(p) clearEvent(p)
#define KeWaitForSingleObject(p,w,m,a,t) waitEvent(p,t)
#define LVP_FRAME_COPY_POLL_US 200000u
#define STATUS_SUCCESS 0
static int stopped,barriers,race,irq,storm;
static ULONG timeUs,finishUs,quantumUs,spurious,waits,slot;
static void advanceClock(ULONG us){timeUs+=us;if(timeUs>=finishUs)slot=123;}
static void clearEvent(KEVENT* p){*p=0;if(race)slot=123;}
static int waitEvent(KEVENT* p,LARGE_INTEGER *tick);
#include "ps4_fence.h"
PS4_COUNTERS Ps4Stats;
static int waitEvent(KEVENT* p,LARGE_INTEGER *tick){
    assert(Ps4FrameWaiting && tick->QuadPart<0 && tick->QuadPart>=-10000 && p==&Ps4FrameWake);
    ++waits;
    if(storm || spurious){
        if(spurious)--spurious;
        advanceClock(1);Ps4FrameSignal();
    }else if(irq && finishUs-timeUs<=quantumUs){
        advanceClock(finishUs-timeUs);Ps4FrameSignal();
    }else advanceClock(quantumUs);
    if(*p){*p=0;return STATUS_SUCCESS;}
    return 0x102;
}
static ULONG run(ULONG done,ULONG quantum,int trap,int hit,int expected){
    ULONG elapsed=ULONG_MAX;
    finishUs=done;quantumUs=quantum;irq=hit;
    timeUs=waits=barriers=0;slot=321;
    assert(Ps4WaitForFrame(&slot,123,trap,&elapsed)==expected);
    assert(!Ps4FrameWaiting && barriers==expected && elapsed==(stopped?0:timeUs));
    return elapsed;
}
int main(void){
    Ps4FrameReset();Ps4FrameSignal();assert(!Ps4FrameWake);
    assert(run(8,15625,1,1,1)==8 && !waits);
    assert(run(42,15625,1,1,1)==42 && waits==1 && Ps4Stats.Signals==1);
    assert(run(8000,15625,1,1,1)==8000 && waits==1);
    spurious=17;
    assert(run(777,15625,1,1,1)==777 && waits==18);
    race=1;assert(run(2000,15625,1,0,1)==24 && !waits);race=0;
    assert(run(900,15625,1,0,1)==15649 && Ps4FrameMisses==1);
    assert(run(900,15625,1,0,1)==15649 && Ps4FrameMisses==2);
    assert(run(90,15625,1,0,1)==90 && !waits);
    assert(run(600,15625,1,1,1)==600 && !Ps4FrameMisses);
    assert(run(50,15625,0,0,1)==50 && !waits);
    assert(run(ULONG_MAX,15625,1,1,0)==203149 && waits==13);
    stopped=1;assert(!run(ULONG_MAX,1000,1,0,0) && waits==200);
    storm=1;assert(!run(ULONG_MAX,1000,1,1,0) && waits==8192);
    storm=stopped=0;
    assert(Ps4Stats.Timeouts==3 && Ps4Stats.CopyWaitUs>0);
    Ps4FrameReset();assert(!Ps4Stats.CopyWaitUs && !Ps4Stats.Signals && !Ps4FrameMisses);
    for(ULONG i=1;i<=100000;i++){
        spurious=i%13;
        ULONG t=run(i,(i&1)?15625:1000,1,1,1);
        assert(t>=i && t<=i+1 && !Ps4Stats.Timeouts);
    }
    puts("PASS 100000 interrupt fence schedules, early and late completion, shared traps, missing MSI, coarse ticks, clock stall and storm");
    return 0;
}
