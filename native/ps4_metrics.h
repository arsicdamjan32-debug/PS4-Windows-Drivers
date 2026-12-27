// SPDX-License-Identifier: MIT
#pragma once
#include "ps4gpu_ioctl.h"
#include "ps4_counters.h"
extern PS4GPU_PROBE Ps4Probe;
// Single adapter enforced by adapter_owner. No pointers held across callbacks.
extern volatile LONG64 Ps4Presents, Ps4Temp;
extern volatile LONG Ps4Power, Ps4Irq;
#ifdef PS4_METRICS_OWNER
PS4_COUNTERS Ps4Stats;
volatile LONG64 Ps4Presents, Ps4Temp;
volatile LONG Ps4Power, Ps4Irq;
// Opt-in lifecycle events only. No event writes in the present loop.
static REGHANDLE Ps4Provider;
static const GUID Ps4ProviderId={0xa02d38cd,0x31e1,0x4786,{0x95,0x9b,0xd4,0x85,0x7b,0x61,0xe4,0x76}};
_IRQL_requires_(PASSIVE_LEVEL)
static void Ps4MetricsStart(BC250_DEVICE* d, ULONG irq)
{
    InterlockedExchange64(&Ps4Presents,0);
    InterlockedExchange64(&Ps4Stats.Start100ns,KeQueryInterruptTime());
    InterlockedExchange(&Ps4Power,PowerDeviceD0);
    InterlockedExchange64(&Ps4Temp,0);
    InterlockedExchange(&Ps4Irq,irq);
    if (NT_SUCCESS(EtwRegister(&Ps4ProviderId,NULL,NULL,&Ps4Provider)))
        EtwWriteString(Ps4Provider,4,1,NULL,d->FullWddm ? L"WDDM started" : L"Display started");
}
_IRQL_requires_(PASSIVE_LEVEL)
static void Ps4MetricsStop(void)
{
    InterlockedExchange64(&Ps4Stats.Start100ns,0);
    InterlockedExchange(&Ps4Power,PowerDeviceUnspecified);
    if (Ps4Provider) {
        EtwWriteString(Ps4Provider,4,1,NULL,L"Display stopping");
        EtwUnregister(Ps4Provider);
        Ps4Provider=0;
    }
}
#endif
#ifdef PS4_METRICS_QUERY
_IRQL_requires_max_(PASSIVE_LEVEL)
static NTSTATUS Ps4Query(_In_ const BC250_DEVICE* d, _In_ const DXGKARG_ESCAPE* e)
{
    PS4GPU_DIAGNOSTICS info;
    PS4GPU_QUERY q;
    int extended;
    if (!e || !d) return STATUS_INVALID_PARAMETER;
    extended = e->PrivateDriverDataSize == sizeof(info);
    if (!e->pPrivateDriverData || (!extended && e->PrivateDriverDataSize!=sizeof(q))) return STATUS_INFO_LENGTH_MISMATCH;
    if (e->Flags.Value || e->hContext || e->hDevice) return STATUS_INVALID_PARAMETER;
    if (extended) {
        RtlCopyMemory(&info,e->pPrivateDriverData,sizeof(info));
        if (info.Base.Code!=IOCTL_PS4GPU_DIAGNOSTICS) return STATUS_NOT_SUPPORTED;
        if (info.Base.Version!=PS4GPU_ABI_DIAGNOSTICS) return STATUS_REVISION_MISMATCH;
        if (!Ps4DiagnosticsValid(&info,sizeof(info))) return STATUS_INVALID_PARAMETER;
        info.Start100ns = InterlockedCompareExchange64(&Ps4Stats.Start100ns,0,0);
        if (!info.Start100ns) return STATUS_DEVICE_NOT_READY;
        q = info.Base;
    } else {
        RtlCopyMemory(&q,e->pPrivateDriverData,sizeof(q));
        if (q.Code!=IOCTL_PS4GPU_QUERY) return STATUS_NOT_SUPPORTED;
        if (q.Version!=PS4GPU_ABI) return STATUS_REVISION_MISMATCH;
        if (!Ps4QueryValid(&q,sizeof(q))) return STATUS_INVALID_PARAMETER;
    }
    if (!d->Started || d->StopDone) return STATUS_DEVICE_NOT_READY;
    q.Power=InterlockedCompareExchange(&Ps4Power,0,0);
    q.Pci=d->PciId;
    q.Caps=PS4GPU_PRESENTS|PS4GPU_POWER;
    q.Presents=InterlockedCompareExchange64(&Ps4Presents,0,0);
    q.Interrupt=InterlockedCompareExchange(&Ps4Irq,0,0);
    if (q.Interrupt) q.Caps|=PS4GPU_IRQ;
    if (d->FullWddm) q.Caps|=PS4GPU_WDDM;
    if (d->FramebufferCacheProtect==PAGE_WRITECOMBINE) q.Caps|=PS4GPU_WC;
    q.Width=d->Post.Width; q.Height=d->Post.Height; q.Pitch=d->Post.Pitch;
    if (d->VramEnabled && d->VramLength) { q.VramBytes=d->VramLength; q.Caps|=PS4GPU_VRAM_SIZE; }
    // Cache only, populated by the normal adapter performance query.
    if (q.Power==PowerDeviceD0) {
        unsigned long long sample=InterlockedCompareExchange64(&Ps4Temp,0,0);
        if (KeQueryInterruptTime()/10000u-(sample>>16)<=5000u) q.Temperature=(unsigned)(sample & 0xffffu);
    }
    if (q.Temperature) q.Caps|=PS4GPU_TEMPERATURE;
    if (extended) {
        info.Base = q;
        info.DiagnosticCaps = PS4_DIAG_HANDOFF;
        info.Probe = Ps4Probe;
        // Values are independent cumulative samples. No MMIO or pointer
        // traversal into paging or scheduler state during a diagnostic read.
#define PS4_TAKE(field) info.field=(unsigned long long)InterlockedCompareExchange64(&Ps4Stats.field,0,0)
        if (d->FullWddm) {
            info.DiagnosticCaps |= PS4_DIAG_WDDM | (unsigned)InterlockedCompareExchange(&Ps4Stats.EngineCaps,0,0);
            PS4_TAKE(VBlank); PS4_TAKE(TimerTicks); PS4_TAKE(PageFlips); PS4_TAKE(FlipSkips);
            PS4_TAKE(SdmaBlits); PS4_TAKE(CopyBatches); PS4_TAKE(CopyWaitUs); PS4_TAKE(Sleeps);
            PS4_TAKE(Signals); PS4_TAKE(Timeouts); PS4_TAKE(CpuBlits); PS4_TAKE(Recoveries);
            PS4_TAKE(GfxSubmits); PS4_TAKE(SdmaSubmits); PS4_TAKE(PagingSubmits);
        } else {
            info.DiagnosticCaps |= PS4_DIAG_DESKTOP;
            PS4_TAKE(DamageRects); PS4_TAKE(CopyRects); PS4_TAKE(CopyBytes);
        }
#undef PS4_TAKE
        info.Sample100ns = KeQueryInterruptTime();
        if (info.Sample100ns < info.Start100ns || !d->Started || d->StopDone ||
            info.Start100ns != (unsigned long long)InterlockedCompareExchange64(&Ps4Stats.Start100ns,0,0) ||
            q.Power != (unsigned)InterlockedCompareExchange(&Ps4Power,0,0)) return STATUS_DEVICE_NOT_READY;
        RtlCopyMemory(e->pPrivateDriverData,&info,sizeof(info));
    } else RtlCopyMemory(e->pPrivateDriverData,&q,sizeof(q));
    return STATUS_SUCCESS;
}
#endif
