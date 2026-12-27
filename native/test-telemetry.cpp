// SPDX-License-Identifier: MIT
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <winternl.h>
#include <d3dkmthk.h>
#include <cassert>
#include <cstdio>
#include "../src/Telemetry.h"
int main(){
    unsigned pci=0x99241002u, calls=0,version=0;
    PS4GPU_DIAGNOSTICS output{};
    NTSTATUS status=0;
    bool legacy=false;
    auto send=[&](void* ptr,UINT bytes)->NTSTATUS{
        ++calls;
        auto& q=*static_cast<PS4GPU_QUERY*>(ptr);
        if(bytes==sizeof(output)){
            auto& d=*static_cast<PS4GPU_DIAGNOSTICS*>(ptr);
            assert(Ps4DiagnosticsValid(&d,bytes));
            if(legacy)return NTSTATUS(0xc0000004u);
            d.Start100ns=123;d.Sample100ns=456;d.DiagnosticCaps=5;
        }else assert(Ps4QueryValid(&q,bytes));
        q.Caps=7;q.Pci=pci;q.Width=1920;q.Height=1080;q.Pitch=7680;q.Power=1;
        return 0;
    };
    using LiverpoolTelemetry::read;
    using LiverpoolTelemetry::extended;
    assert(read(pci,version,output,status,send)==2 && calls==1 && version==2);
    for(unsigned i=0;i<32;++i){
        auto bad=output;bad.Base.Pci^=1u<<i;assert(!extended(bad,pci));
        bad=output;bad.Base.Bytes^=1u<<i;assert(!extended(bad,pci));
        bad=output;bad.Base.Version^=1u<<i;assert(!extended(bad,pci));
        bad=output;bad.Base.Code^=1u<<i;assert(!extended(bad,pci));
        bad=output;bad.Base.Reserved|=1u<<i;assert(!extended(bad,pci));
    }
    for(unsigned i=0;i<9;++i){
        unsigned count=0;
        auto malformed=[&](void* ptr,UINT n)->NTSTATUS{
            ++count;assert(n==sizeof(output));send(ptr,n);
            auto& d=*static_cast<PS4GPU_DIAGNOSTICS*>(ptr);
            switch(i){
                case 0:d.Start100ns=0;break;case 1:d.Sample100ns=1;break;case 2:d.Base.Pitch=4;break;
                case 3:d.Base.Power=5;break;case 4:d.DiagnosticCaps=3;break;case 5:d.Probe.Checks=0x2000;break;
                case 6:d.Base.Temperature=65535;break;case 7:d.Base.Interrupt=3;break;
                case 8:return NTSTATUS(0xc00000a3u);
            }
            return 0;
        };
        assert(!read(pci,version,output,status,malformed) && count==1 && version==2 && !output.Base.Caps && status<0);
    }
    legacy=true;version=calls=0;
    assert(read(pci,version,output,status,send)==1 && calls==2 && !output.DiagnosticCaps);
    assert(read(pci,version,output,status,send)==1 && calls==3 && version==1);
    puts("PASS 160 ABI reply mutations, 9 malformed or transient responses and cached ABI 1 fallback");
}
