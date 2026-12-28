// SPDX-License-Identifier: MIT
// Gladius, dedicated SDMA0 in physical VRAM. No paging, interrupts, graphics
// rings or user-provided packets. Register definitions and ring protocol from
// the MIT Liverpool port of AMD's cik_sdma.c (Copyright Advanced Micro Devices).
#pragma once
#include "gladius_packets.h"
BOOLEAN GlMove(BC250_DEVICE*,const DXGKARG_PRESENT_DISPLAYONLY*);
BOOLEAN GlFill(const BC250_DEVICE*,const DXGKARG_PRESENT_DISPLAYONLY*,RECT);
void GlStop(BC250_DEVICE*);
void GlQuiesce(BC250_DEVICE*);
void GlInvalidate(void);
void GlFullFrame(void);
BOOLEAN GlUnsafe(void);
BOOLEAN GlCanCopy(const BC250_DEVICE*);
BOOLEAN GlBlank(BC250_DEVICE*);
#ifdef GL_IMPLEMENTATION
// adapter_owner.c guarantees one device. Serialize power-down against transfers.
static EX_PUSH_LOCK GlLock;
// ResetDevice runs above DISPATCH_LEVEL. Keep the lifetime gate outside Gl
// so a fresh start cannot erase a reader while it checks admission.
static volatile LONG GlClosed=1, GlReaders;
// A submitted transfer may outlive a failure report. Neither HALT nor a
// successful register readback proves all memory transactions have drained.
// 1 = scratch only, 2 = reads or writes the post-display surface.
static volatile LONG GlOutstanding;
static struct {
    BC250_DEVICE* Owner;
    LVP_HW Hw;
    volatile ULONG* Tail;
    ULONGLONG Mc;
    volatile LONG Running, Valid;
    ULONG State, Sequence, Moves, Fills;
    BOOLEAN Touched;
} Gl;

static void GlEnter(void) { KeEnterCriticalRegion(); ExAcquirePushLockExclusive(&GlLock); }
static void GlLeave(void) { ExReleasePushLockExclusive(&GlLock); KeLeaveCriticalRegion(); }
void GlInvalidate(void) { InterlockedExchange(&Gl.Valid,0); }
void GlFullFrame(void) { if (Gl.Running) InterlockedExchange(&Gl.Valid,1); }
BOOLEAN GlUnsafe(void) { return GlOutstanding==2; }

// Snapshot only at transitions, first hardware operation and desktop confirmation.
static void GlReport(void)
{
    ULONG data[6]={GL_REQUEST,Gl.State,Gl.Moves,Gl.Fills,0,0};
    LARGE_INTEGER now;
    HANDLE key;
    UNICODE_STRING name;
    if (!Gl.Owner || KeGetCurrentIrql()!=PASSIVE_LEVEL) return;
    KeQuerySystemTime(&now);
    RtlCopyMemory(data+4,&now.QuadPart,8);
    if (!NT_SUCCESS(IoOpenDeviceRegistryKey(Gl.Owner->PhysicalDeviceObject,PLUGPLAY_REGKEY_DRIVER,KEY_SET_VALUE,&key))) return;
    RtlInitUnicodeString(&name,L"GladiusLastCopy");
    (void)ZwSetValueKey(key,&name,0,REG_BINARY,data,sizeof(data));
    ZwClose(key);
}

// Consume the one-shot request and persist its removal before any GPU write.
static BOOLEAN GlConsume(BC250_DEVICE* d)
{
    HANDLE key;
    UNICODE_STRING name;
    ULONG bytes;
    union {KEY_VALUE_PARTIAL_INFORMATION v; UCHAR raw[sizeof(KEY_VALUE_PARTIAL_INFORMATION)+4];} b;
    BOOLEAN ok=FALSE;
    if (d->PciId!=0x99241002u || KeGetCurrentIrql()!=PASSIVE_LEVEL ||
        !NT_SUCCESS(IoOpenDeviceRegistryKey(d->PhysicalDeviceObject,PLUGPLAY_REGKEY_DRIVER,KEY_QUERY_VALUE|KEY_SET_VALUE,&key))) return FALSE;
    RtlInitUnicodeString(&name,L"GladiusCopyOnce");
    if (NT_SUCCESS(ZwQueryValueKey(key,&name,KeyValuePartialInformation,&b.v,sizeof(b),&bytes)) &&
        b.v.Type==REG_DWORD && b.v.DataLength==4 && LvpLe32(b.v.Data)==GL_REQUEST &&
        NT_SUCCESS(ZwDeleteValueKey(key,&name)) && NT_SUCCESS(ZwFlushKey(key))) ok=TRUE;
    ZwClose(key);
    return ok;
}

static ULONG GlRead(ULONG reg) { return LvpRead(&Gl.Hw,reg); }
static void GlWrite(ULONG reg, ULONG value) { LvpWrite(&Gl.Hw,reg,value); }
static void GlKick(LVP_HW* hw,LVP_RING* r) { LvpWrite(hw,LVP_mmSDMA0_GFX_RB_WPTR,r->Wptr*4u); }
static ULONG GlPointer(LVP_HW* hw,LVP_RING* r) { return (LvpRead(hw,LVP_mmSDMA0_GFX_RB_RPTR)>>2)&(r->Dwords-1); }

static void GlHalt(void)
{
    InterlockedExchange(&Gl.Running,0);
    GlInvalidate();
    if (Gl.Touched && Gl.Hw.Mmio) {
        GlWrite(LVP_mmSDMA0_GFX_RB_CNTL,0);
        GlWrite(LVP_mmSDMA0_F32_CNTL,GlRead(LVP_mmSDMA0_F32_CNTL)|LVP_SDMA_F32_CNTL_HALT);
        (void)GlRead(LVP_mmSDMA0_F32_CNTL);
    }
}
void GlQuiesce(BC250_DEVICE* d)
{
    InterlockedIncrement(&GlReaders);
    if (!InterlockedCompareExchange(&GlClosed,0,0) && d && Gl.Owner==d) GlHalt();
    InterlockedDecrement(&GlReaders);
}

// GlLock protects the mapping. Only the exact submitted fence permits a CPU
// retry, and even then SDMA stays disabled for the rest of this start.
static void GlCheckLateFence(void)
{
    if (GlOutstanding && Gl.Tail && Gl.Sequence && Gl.Tail[GL_FENCE/4]==Gl.Sequence) {
        KeMemoryBarrier();
        InterlockedExchange(&GlOutstanding,0);
        if (Gl.State==9) { Gl.State=8; GlReport(); }
    }
}
BOOLEAN GlCanCopy(const BC250_DEVICE* d)
{
    if (!GlUnsafe()) return TRUE;
    if (KeGetCurrentIrql()!=PASSIVE_LEVEL) return FALSE;
    GlEnter();
    if (d && Gl.Owner==d) GlCheckLateFence();
    GlLeave();
    return !GlUnsafe();
}

BOOLEAN GlBlank(BC250_DEVICE* d)
{
    BOOLEAN safe;
    if (KeGetCurrentIrql()!=PASSIVE_LEVEL) return FALSE;
    GlEnter();
    GlInvalidate();
    if (Gl.Owner==d) GlCheckLateFence();
    safe=!GlUnsafe();
    if (safe) RtlZeroMemory(d->Framebuffer,d->FramebufferLength);
    GlLeave();
    return safe;
}

static void GlRelease(void)
{
    LARGE_INTEGER pause;
    pause.QuadPart=-10000;
    InterlockedExchange(&GlClosed,1);
    // Only passive teardown may wait for a register-only reset callback.
    while (InterlockedCompareExchange(&GlReaders,0,0))
        (void)KeDelayExecutionThread(KernelMode,FALSE,&pause);
    GlHalt();
    GlCheckLateFence();
    Gl.Touched=FALSE;
    if (Gl.Tail) MmUnmapIoSpace((PVOID)Gl.Tail,GL_TAIL);
    if (Gl.Hw.Mmio) MmUnmapIoSpace((PVOID)Gl.Hw.Mmio,Gl.Hw.MmioBytes);
    Gl.Tail=NULL; Gl.Hw.Mmio=NULL;
    LvpUcodeFree(&Gl.Hw);
}
void GlStop(BC250_DEVICE* d)
{
    if (KeGetCurrentIrql()!=PASSIVE_LEVEL) { GlQuiesce(d);return; }
    GlEnter();
    if (Gl.Owner==d) {
        if (Gl.Running) { Gl.State=7; GlReport(); }
        GlRelease();Gl.Owner=NULL;
    }
    GlLeave();
}

static BOOLEAN GlSubmit(ULONG* packet,ULONG count)
{
    volatile ULONG* done=Gl.Tail+GL_FENCE/4;
    ULONGLONG start,qpc;
    ULONG stalls=0;
    if (!count || count>GL_PACKET-4u || !Gl.Running) return FALSE;
    if (!++Gl.Sequence) ++Gl.Sequence;
    *done=0; KeMemoryBarrier();
    count+=GlFence(packet+count,Gl.Mc+GL_FENCE,Gl.Sequence);
    if (!LvpRingSubmit(&Gl.Hw,&Gl.Hw.Sdma[0],packet,count)) return FALSE;
    // A normal clock tick can exceed the entire 5 ms budget. Bound both
    // elapsed time and the number of 2 us stalls, even on a frozen clock.
    start=KeQueryInterruptTimePrecise(&qpc);
    while (*done!=Gl.Sequence) {
        if (!Gl.Running || stalls>=2500u || KeQueryInterruptTimePrecise(&qpc)-start>=50000ull) {
            InterlockedExchange(&GlOutstanding,Gl.State==6 ? 2 : 1);
            return FALSE;
        }
        ++stalls;
        KeStallExecutionProcessor(2);
    }
    KeMemoryBarrier();
    return !Gl.Hw.WritesRefused && !Gl.Hw.OutOfRange && Gl.Running;
}

// Exercise both real packet kinds on offscreen memory, with row padding and canaries.
static BOOLEAN GlTest(void)
{
    ULONG i,p[GL_PACKET],n;
    volatile ULONG* src=Gl.Tail+GL_SCRATCH/4;
    volatile ULONG* dst=src+1024;
    const ULONGLONG mc=Gl.Mc+GL_SCRATCH;
    for (i=0;i<256;i++) { src[i]=0xACC00000u+i;dst[i]=0x11223344u; }
    n=LvpEmitSdmaFill(p,mc+4096+4,0x00C0FFEEu,512);
    if (!GlSubmit(p,n)) return FALSE;
    for (i=0;i<256;i++) if (dst[i]!=(i>0 && i<=128?0x00C0FFEEu:0x11223344u)) return FALSE;
    n=LvpEmitSdmaCopyRect32(p,mc,16,mc+4096,20,12,8);
    if (!GlSubmit(p,n)) return FALSE;
    for (i=0;i<256;i++) {
        ULONG expected=(i<160 && i%20<12)?0xACC00000u+(i/20)*16+i%20:
                       (i>0 && i<=128?0x00C0FFEEu:0x11223344u);
        if (dst[i]!=expected) return FALSE;
    }
    return TRUE;
}

// Consume only the idle engine handed off by phase4. No reset of another block.
static BOOLEAN GlInitialize(BC250_DEVICE* d, PHYSICAL_ADDRESS bar, ULONG barBytes)
{
    LVP_RING* ring=&Gl.Hw.Sdma[0];
    ULONG loc,mb,halt,rb;
    PHYSICAL_ADDRESS cpu;
    ULONGLONG total;
    if (d->FullWddm || d->Post.PhysicAddress.QuadPart!=0x100000000LL || d->Post.Width!=1920 ||
        d->Post.Height!=1080 || d->Post.Pitch<7680 || d->Post.Pitch>8192 || (d->Post.Pitch&3) ||
        !bar.QuadPart || barBytes<0xE000u) return FALSE;
    Gl.Hw.Device=d;
    Gl.State=2;
    if (!NT_SUCCESS(LvpUcodeLoad(&Gl.Hw)) || !Gl.Hw.FwLoaded || Gl.Hw.Fw[LVP_FW_SDMA].Info.Words!=1050) return FALSE;
    Gl.State=3;
    Gl.Hw.MmioBytes=0xE000u;
    Gl.Hw.Mmio=(volatile UCHAR*)MmMapIoSpaceEx(bar,Gl.Hw.MmioBytes,PAGE_READWRITE|PAGE_NOCACHE);
    if (!Gl.Hw.Mmio) return FALSE;
    loc=GlRead(LVP_mmMC_VM_FB_LOCATION);mb=GlRead(LVP_mmCONFIG_MEMSIZE);
    if (!Ps4Reservation(loc,GlRead(LVP_mmMC_VM_FB_OFFSET),mb)) return FALSE;
    total=(ULONGLONG)mb<<20;
    if (!NT_SUCCESS(Ps4CheckRamRange(0x100000000ull,total))) return FALSE;
    Gl.Mc=GL_SCREEN+total-GL_TAIL;
    cpu.QuadPart=(LONGLONG)(0x100000000ull+total-GL_TAIL);
    Gl.Tail=(volatile ULONG*)MmMapIoSpaceEx(cpu,GL_TAIL,PAGE_READWRITE|PAGE_WRITECOMBINE);
    if (!Gl.Tail) return FALSE;
    Gl.State=4;
    halt=GlRead(LVP_mmSDMA0_F32_CNTL);
    if (halt!=LVP_SDMA_F32_CNTL_HALT || (GlRead(LVP_mmSDMA0_GFX_RB_CNTL)&LVP_SDMA_RB_CNTL_RB_ENABLE) ||
        (GlRead(LVP_mmSDMA0_GFX_IB_CNTL)&LVP_SDMA_IB_CNTL_IB_ENABLE) || GlRead(LVP_mmSRBM_GFX_CNTL)!=0 ||
        (GlRead(LVP_mmVM_CONTEXT0_CNTL)&LVP_VM_CONTEXT_ENABLE) || GlRead(LVP_mmSRBM_SOFT_RESET)!=0 ||
        (GlRead(LVP_mmSDMA0_CNTL)&LVP_SDMA_CNTL_AUTO_CTXSW_ENABLE) || Gl.Hw.OutOfRange) return FALSE;
    ring->Data=Gl.Tail; ring->Dwords=GL_RING/4; ring->AlignMask=15; ring->Nop=LVP_SDMA_NOP;
    ring->SetWptr=GlKick;ring->GetRptr=GlPointer;
    KeInitializeSpinLock(&ring->Lock);LvpRingReset(ring);KeMemoryBarrier();
    Gl.State=5;Gl.Touched=TRUE;
    LvpUcodeWrite(&Gl.Hw,&Gl.Hw.Fw[LVP_FW_SDMA],LVP_mmSDMA0_UCODE_ADDR,LVP_mmSDMA0_UCODE_DATA);
    GlWrite(LVP_mmSDMA0_GFX_VIRTUAL_ADDR,0);
    GlWrite(LVP_mmSDMA0_GFX_APE1_CNTL,0);
    rb=LvpDwordRbSize(GL_RING);
    GlWrite(LVP_mmSDMA0_GFX_RB_CNTL,rb);
    GlWrite(LVP_mmSDMA0_GFX_RB_RPTR,0);GlWrite(LVP_mmSDMA0_GFX_RB_WPTR,0);
    GlWrite(LVP_mmSDMA0_GFX_RB_BASE,(ULONG)(Gl.Mc>>8));GlWrite(LVP_mmSDMA0_GFX_RB_BASE_HI,0);
    // No RPTR writeback or indirect buffers. Refuse to unhalt on any mismatch.
    if (GlRead(LVP_mmSDMA0_GFX_RB_BASE)!=(ULONG)(Gl.Mc>>8) || GlRead(LVP_mmSDMA0_GFX_RB_BASE_HI) ||
        GlRead(LVP_mmSDMA0_GFX_RB_RPTR) || GlRead(LVP_mmSDMA0_GFX_RB_WPTR) ||
        GlRead(LVP_mmSDMA0_GFX_RB_CNTL)!=rb || Gl.Hw.WritesRefused || Gl.Hw.OutOfRange) return FALSE;
    GlWrite(LVP_mmSDMA0_GFX_RB_CNTL,rb|LVP_SDMA_RB_CNTL_RB_ENABLE);
    GlWrite(LVP_mmSDMA0_F32_CNTL,0);
    InterlockedExchange(&Gl.Running,1);
    if (!GlTest()) return FALSE;
    Gl.State=6;
    return TRUE;
}

static void GlBegin(BC250_DEVICE* d,PHYSICAL_ADDRESS bar,ULONG bytes,BOOLEAN ready)
{
    GlEnter();
    if (!Gl.Owner) {
        RtlZeroMemory(&Gl,sizeof(Gl));Gl.Owner=d;
        InterlockedExchange(&GlClosed,0);
        if (GlOutstanding) {
            // A device restart can reuse the image. Never recycle a ring,
            // scratch area or fence while an old submission is unresolved.
            (void)GlConsume(d);
            Gl.State=GlUnsafe()?9:5;
        } else if (GlConsume(d)) {
            Gl.State=1;GlReport();
            if (!ready || !GlInitialize(d,bar,bytes)) GlRelease();
            else LvpUcodeFree(&Gl.Hw);
        }
        GlReport();
    }
    GlLeave();
}
static void GlConfirmed(void) { GlEnter();if (Gl.Running) GlReport();GlLeave(); }
static BOOLEAN GlComplete(BOOLEAN ok,BOOLEAN move)
{
    if (!ok) {
        GlQuiesce(Gl.Owner);Gl.State=GlUnsafe()?9:8;GlReport();
    } else {
        if (move) ++Gl.Moves; else ++Gl.Fills;
        if ((move && Gl.Moves==1) || (!move && Gl.Fills==1)) GlReport();
    }
    return ok;
}
BOOLEAN GlMove(BC250_DEVICE* d,const DXGKARG_PRESENT_DISPLAYONLY* present)
{
    GL_MOVE plan;
    ULONG p[GL_PACKET],n;
    BOOLEAN ok=FALSE;
    RECT r;
    if (present->NumMoves!=1 || !Gl.Running || !Gl.Valid || KeGetCurrentIrql()!=PASSIVE_LEVEL) return FALSE;
    r=present->pMoves[0].DestRect;
    if (!GlPlan(&plan,present->pMoves[0].SourcePoint.x,present->pMoves[0].SourcePoint.y,
                r.left,r.top,r.right,r.bottom,d->Post.Pitch/4)) return FALSE;
    GlEnter();
    if (Gl.Owner==d && Gl.Running && Gl.Valid) {
        // GlPlan has already bounded both boxes to this 1920x1080 surface.
        // Only disjoint boxes can use one existing SDMA copy and one fence.
        LONG x=present->pMoves[0].SourcePoint.x, y=present->pMoves[0].SourcePoint.y;
        if (x>=r.right || y>=r.bottom || x+(LONG)plan.Width<=r.left || y+(LONG)plan.Height<=r.top) {
            n=LvpEmitSdmaCopyRect32(p,plan.Src,plan.Pitch,plan.Dst,plan.Pitch,plan.Width,plan.Height);
            ok=GlSubmit(p,n);
        } else {
            n=GlMovePacket(p,&plan,Gl.Mc+GL_SCRATCH,0);ok=GlSubmit(p,n);
            if (ok) { n=GlMovePacket(p,&plan,Gl.Mc+GL_SCRATCH,1);ok=GlSubmit(p,n); }
        }
        GlComplete(ok,TRUE);
    }
    GlLeave();return ok;
}
BOOLEAN GlFill(const BC250_DEVICE* d,const DXGKARG_PRESENT_DISPLAYONLY* present,RECT r)
{
    ULONG p[GL_PACKET],n,i,color;
    const ULONG* src;
    BOOLEAN ok=FALSE;
    if (!Gl.Running || KeGetCurrentIrql()!=PASSIVE_LEVEL || r.left!=0 || r.right!=1920 ||
        d->Post.Pitch!=7680 || present->Pitch!=7680 || r.top<0 || r.bottom>1080 || r.bottom-r.top<35 ||
        ((ULONG_PTR)present->pSource&3)) return FALSE;
    src=(const ULONG*)present->pSource+(SIZE_T)r.top*1920; color=src[0];
    n=(r.bottom-r.top)*1920u;
    if (src[n-1]!=color || src[n/2]!=color) return FALSE;
    for (i=1;i<n;i++) if (src[i]!=color) return FALSE;
    n=GlFillPacket(p,r.top,r.bottom,color);
    GlEnter();
    if (Gl.Owner==d && Gl.Running) ok=GlComplete(GlSubmit(p,n),FALSE);
    GlLeave();return ok;
}
#endif
