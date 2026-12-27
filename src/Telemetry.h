// SPDX-License-Identifier: MIT
#pragma once
#include "../native/ps4gpu_ioctl.h"

// A result authorizes a renderer only on the adapter selected by KMT. Keep
// the same reply checks in the full and minimal UI. Reject a malformed v2
// response rather than silently discarding its evidence and trying again.
namespace LiverpoolTelemetry {
static inline bool basic(const PS4GPU_QUERY& q,unsigned pci){
    return pci && q.Pci==pci && !q.Reserved && (q.Caps&PS4GPU_PRESENTS) &&
        !(q.Caps&~127u) && q.Power<=4 && q.Interrupt<=2 && q.Temperature<=1500 &&
        q.Width && q.Height && q.Width<=16384 && q.Height<=16384 &&
        q.Pitch>=q.Width*4u && q.Pitch<=65536u && !(q.Pitch&3u);
}
static inline bool extended(const PS4GPU_DIAGNOSTICS& d,unsigned pci){
    const auto& q=d.Base;
    unsigned mode=(q.Caps&PS4GPU_WDDM)?PS4_DIAG_WDDM:PS4_DIAG_DESKTOP;
    return q.Code==IOCTL_PS4GPU_DIAGNOSTICS && q.Version==PS4GPU_ABI_DIAGNOSTICS &&
        q.Bytes==sizeof(d) && basic(q,pci) && !(d.DiagnosticCaps&~PS4_DIAG_VALID_BITS) &&
        (d.DiagnosticCaps&(PS4_DIAG_WDDM|PS4_DIAG_DESKTOP))==mode &&
        !(d.Probe.Checks&~PS4_PROBE_VALID_BITS) && d.Start100ns && d.Sample100ns>=d.Start100ns;
}
// On a known v1 adapter skip the incompatible round-trip. Never cache a
// transient D-state error as an ABI downgrade. A new adapter gets a fresh cache.
template<class Escape>
static int read(unsigned pci,unsigned& version,PS4GPU_DIAGNOSTICS& out,NTSTATUS& status,Escape send){
    out={};
    if(version!=1){
        PS4GPU_DIAGNOSTICS d{};
        d.Base.Code=IOCTL_PS4GPU_DIAGNOSTICS;
        d.Base.Version=PS4GPU_ABI_DIAGNOSTICS;
        d.Base.Bytes=sizeof(d);
        status=send(&d,sizeof(d));
        if(status>=0){
            if(!extended(d,pci)){status=NTSTATUS(0xc000003eu);return 0;}
            out=d;version=2;return 2;
        }
        switch(static_cast<unsigned>(status)){
        case 0xc0000004u: case 0xc000000du: case 0xc0000023u: // old size or invalid argument
        case 0xc0000059u: case 0xc00000bbu: break; // revision or unsupported
        default:return 0;
        }
    }
    PS4GPU_QUERY q{};
    q.Code=IOCTL_PS4GPU_QUERY;q.Version=PS4GPU_ABI;q.Bytes=sizeof(q);
    status=send(&q,sizeof(q));
    if(status<0)return 0;
    if(q.Code!=IOCTL_PS4GPU_QUERY || q.Version!=PS4GPU_ABI || q.Bytes!=sizeof(q) || !basic(q,pci)){
        status=NTSTATUS(0xc000003eu);return 0;
    }
    out.Base=q;version=1;return 1;
}
static inline int query(D3DKMT_HANDLE adapter,unsigned pci,unsigned& version,PS4GPU_DIAGNOSTICS& out,NTSTATUS& status){
    return read(pci,version,out,status,[adapter](void* ptr,UINT bytes){
        D3DKMT_ESCAPE e{};e.hAdapter=adapter;e.Type=D3DKMT_ESCAPE_DRIVERPRIVATE;
        e.pPrivateDriverData=ptr;e.PrivateDriverDataSize=bytes;
        return D3DKMTEscape(&e);
    });
}
}
