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
    puts("PASS ABI v1, 512 bit mutations, 255 invalid lengths, flags, stop, 64-bit fields, D3");
}
