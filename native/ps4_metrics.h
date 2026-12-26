// SPDX-License-Identifier: MIT
#pragma once
#include "ps4gpu_ioctl.h"
// Single adapter enforced by adapter_owner. No pointers held across callbacks.
extern volatile LONG64 Ps4Presents, Ps4Temp;
extern volatile LONG Ps4Power, Ps4Irq;
#ifdef PS4_METRICS_OWNER
volatile LONG64 Ps4Presents, Ps4Temp;
volatile LONG Ps4Power, Ps4Irq;
// Opt-in lifecycle events only. No event writes in the present loop.
static REGHANDLE Ps4Provider;
static const GUID Ps4ProviderId={0xa02d38cd,0x31e1,0x4786,{0x95,0x9b,0xd4,0x85,0x7b,0x61,0xe4,0x76}};
_IRQL_requires_(PASSIVE_LEVEL)
static void Ps4MetricsStart(BC250_DEVICE* d, ULONG irq)
{
    InterlockedExchange64(&Ps4Presents,0);
    InterlockedExchange(&Ps4Power,PowerDeviceD0);
    InterlockedExchange64(&Ps4Temp,0);
    InterlockedExchange(&Ps4Irq,irq);
    if (NT_SUCCESS(EtwRegister(&Ps4ProviderId,NULL,NULL,&Ps4Provider)))
        EtwWriteString(Ps4Provider,4,1,NULL,d->FullWddm ? L"WDDM started" : L"Display started");
}
_IRQL_requires_(PASSIVE_LEVEL)
static void Ps4MetricsStop(void)
{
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
    PS4GPU_QUERY q;
    if (!e->pPrivateDriverData || e->PrivateDriverDataSize!=sizeof(q)) return STATUS_INFO_LENGTH_MISMATCH;
    if (e->Flags.Value || e->hContext || e->hDevice) return STATUS_INVALID_PARAMETER;
    RtlCopyMemory(&q,e->pPrivateDriverData,sizeof(q));
    if (q.Code!=IOCTL_PS4GPU_QUERY) return STATUS_NOT_SUPPORTED;
    if (q.Version!=PS4GPU_ABI) return STATUS_REVISION_MISMATCH;
    if (!Ps4QueryValid(&q,sizeof(q))) return STATUS_INVALID_PARAMETER;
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
    RtlCopyMemory(e->pPrivateDriverData,&q,sizeof(q));
    return STATUS_SUCCESS;
}
#endif
