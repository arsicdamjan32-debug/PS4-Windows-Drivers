// Compile the real escape with stand-ins for serialized kernel operations.
#include <assert.h>
#include <stdio.h>
#include <string.h>
#define _In_
#define _IRQL_requires_max_(x)
#define PS4_METRICS_QUERY
#define STATUS_INFO_LENGTH_MISMATCH -1
#define STATUS_INVALID_PARAMETER -2
#define STATUS_NOT_SUPPORTED -3
#define STATUS_REVISION_MISMATCH -4
#define STATUS_DEVICE_NOT_READY -5
#define STATUS_SUCCESS 0
#define PAGE_WRITECOMBINE 1
#define PowerDeviceD0 1
#define InterlockedCompareExchange(x,y,z) (*(x))
#define InterlockedCompareExchange64(x,y,z) (*(x))
#define RtlCopyMemory memcpy
typedef int LONG, NTSTATUS;
typedef long long LONG64;
typedef struct {void* pPrivateDriverData; unsigned PrivateDriverDataSize; struct { unsigned Value; } Flags; int hContext,hDevice;} DXGKARG_ESCAPE;
typedef struct {unsigned Started,StopDone,PciId,FullWddm,FramebufferCacheProtect,VramEnabled; unsigned long long VramLength; struct {unsigned Width,Height,Pitch;} Post;} BC250_DEVICE;
static unsigned long long now;
#define KeQueryInterruptTime() now
#include "ps4_metrics.h"
PS4_COUNTERS Ps4Stats;
PS4GPU_PROBE Ps4Probe;
volatile LONG64 Ps4Presents=0x100000003LL;
volatile LONG Ps4Power=1,Ps4Irq=2;
volatile LONG64 Ps4Temp=680;
int main(void){
    PS4GPU_QUERY valid={IOCTL_PS4GPU_QUERY,1,64}, q;
    BC250_DEVICE d={1,0,0x99241002,1,1,1,0x180000000ULL,{1920,1080,7680}};
    DXGKARG_ESCAPE e={&q,64};
    for(unsigned i=0;i<512;i++){
        q=valid; ((unsigned char*)&q)[i/8]^=1u<<(i%8);
        PS4GPU_QUERY before=q;
        assert(Ps4Query(&d,&e)<0 && !memcmp(&before,&q,sizeof(q)));
    }
    q=valid;
    for(unsigned i=0;i<256;i++)if(i!=64){e.PrivateDriverDataSize=i;assert(Ps4Query(&d,&e)==-1);}
    e.PrivateDriverDataSize=64;e.Flags.Value=1;assert(Ps4Query(&d,&e)==-2);e.Flags.Value=0;
    d.StopDone=1;assert(Ps4Query(&d,&e)==-5);d.StopDone=0;
    assert(!Ps4Query(&d,&e) && q.Caps==127 && q.Temperature==680 && q.Presents==0x100000003LL && q.VramBytes==d.VramLength);
    now=50010000; q=valid;assert(!Ps4Query(&d,&e) && !q.Temperature);now=0;
    Ps4Power=4; q=valid;assert(!Ps4Query(&d,&e) && !(q.Caps&PS4GPU_TEMPERATURE) && !q.Temperature);
    PS4GPU_DIAGNOSTICS req={{IOCTL_PS4GPU_DIAGNOSTICS,2,256}}, reply;
    DXGKARG_ESCAPE extended={&reply,256};
    for(unsigned i=0;i<2048;i++){
        reply=req;((unsigned char*)&reply)[i/8]^=1u<<(i%8);
        PS4GPU_DIAGNOSTICS before=reply;
        assert(Ps4Query(&d,&extended)<0 && !memcmp(&before,&reply,sizeof(reply)));
    }
    reply=req;
    for(unsigned i=0;i<4096;++i)if(i!=64 && i!=256){
        extended.PrivateDriverDataSize=i;
        assert(Ps4Query(&d,&extended)==STATUS_INFO_LENGTH_MISMATCH);
    }
    assert(Ps4Query(NULL,&extended)<0 && Ps4Query(&d,NULL)<0);
    extended.PrivateDriverDataSize=256;
    assert(Ps4Query(&d,&extended)==STATUS_DEVICE_NOT_READY);
    Ps4Stats.Start100ns=100;now=90000;Ps4Power=1;
    for(unsigned i=0;i<32;++i){extended.Flags.Value=1u<<i;assert(Ps4Query(&d,&extended)==STATUS_INVALID_PARAMETER);}
    extended.Flags.Value=0;extended.hDevice=1;assert(Ps4Query(&d,&extended)==-2);
    extended.hDevice=0;extended.hContext=1;assert(Ps4Query(&d,&extended)==-2);extended.hContext=0;
    Ps4Stats.EngineCaps=PS4_DIAG_SDMA|PS4_DIAG_TRAP_WAIT;
    Ps4Stats.GfxSubmits=0x100000006LL;Ps4Stats.VBlank=123;Ps4Stats.CopyBytes=500;
    Ps4Probe.HTotal=2200;Ps4Probe.VTotal=1125;Ps4Probe.Checks=PS4_PROBE_TIMING;
    assert(!Ps4Query(&d,&extended) && reply.Start100ns==100 && reply.Sample100ns==90000);
    assert(reply.Base.Presents==0x100000003LL && reply.Base.Version==2 && reply.Base.Pci==d.PciId);
    assert(reply.DiagnosticCaps==29 && reply.Probe.HTotal==2200 && reply.Probe.VTotal==1125 && reply.Probe.Checks==64);
    assert(reply.VBlank==123 && !reply.CopyBytes && reply.GfxSubmits==0x100000006LL);
    FILE *file=fopen("ps4-telemetry.bin","wb");assert(file && fwrite(&reply,sizeof(reply),1,file)==1);fclose(file);
    d.FullWddm=0;reply=req;assert(!Ps4Query(&d,&extended) && reply.DiagnosticCaps==3 && !(reply.Base.Caps&4));
    assert(!reply.GfxSubmits && !reply.VBlank && reply.CopyBytes==500);
    reply=req;now=1;assert(Ps4Query(&d,&extended)==STATUS_DEVICE_NOT_READY && !memcmp(&req,&reply,sizeof(req)));
    puts("PASS ABI 2, 2048 bit mutations, 4094 invalid lengths, DOD and WDDM counters, reset, start, flags and handles");
    puts("PASS ABI v1, 512 bit mutations, 255 invalid lengths, flags, stop, 64-bit fields, D3");
}
