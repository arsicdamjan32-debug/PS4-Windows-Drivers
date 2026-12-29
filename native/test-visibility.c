// SPDX-License-Identifier: MIT
// Exercise generated legacy blanking without registers or a kernel driver.
#include <assert.h>
#include <stdio.h>
#include <string.h>
typedef int NTSTATUS,BOOLEAN;
typedef void* PVOID;
typedef struct {int FullWddm,Liverpool,SourceVisible;void* Framebuffer;unsigned FramebufferLength;} BC250_DEVICE;
#define _Inout_
#define _In_
#define TRUE 1
#define FALSE 0
#define STATUS_SUCCESS 0
#define STATUS_IO_TIMEOUT (-1)
#define STATUS_DEVICE_NOT_READY (-2)
#define NT_SUCCESS(s) ((s)>=0)
enum {PowerDeviceD0,PowerDeviceD3};
static int Ps4Power,held,inside,unsafe,refuse,restores,writes;
static void DcnScanoutLock(BC250_DEVICE* d){assert(d && !held);held=1;}
static void DcnScanoutUnlock(BC250_DEVICE* d){assert(d && held);held=0;}
#define Ps4FrameCopyUnsafe() unsafe
static void LiverpoolFlipToFirmware(BC250_DEVICE* d){assert(held && !unsafe);assert(!d->FullWddm || inside);++restores;}
static void RtlZeroMemory(void* p,unsigned n){assert(held && !unsafe && !inside);++writes;memset(p,0,n);}
static NTSTATUS WddmSection(BC250_DEVICE* d,BOOLEAN (*fn)(PVOID),PVOID ctx){
    assert(held && d==ctx && !inside);if(refuse)return STATUS_DEVICE_NOT_READY;
    inside=1;BOOLEAN ok=fn(ctx);inside=0;return ok?STATUS_SUCCESS:STATUS_DEVICE_NOT_READY;
}
#include "visibility.inc"
int main(void){
    unsigned char pixels[64];
    BC250_DEVICE d={1,1,1,pixels,sizeof(pixels)};
    memset(pixels,0xA5,sizeof(pixels));unsafe=1;
    assert(Ps4BlankLegacy(&d)==STATUS_IO_TIMEOUT && !held && !restores && !writes && d.SourceVisible);
    for(unsigned i=0;i<sizeof(pixels);++i)assert(pixels[i]==0xA5);
    unsafe=0;Ps4Power=PowerDeviceD3;
    assert(Ps4BlankLegacy(&d)==STATUS_DEVICE_NOT_READY && !held && !restores && !writes && d.SourceVisible);
    Ps4Power=PowerDeviceD0;refuse=1;
    assert(Ps4BlankLegacy(&d)==STATUS_DEVICE_NOT_READY && !held && !restores && !writes && d.SourceVisible);
    refuse=0;
    assert(Ps4BlankLegacy(&d)==STATUS_SUCCESS && !held && restores==1 && writes==1 && !d.SourceVisible);
    for(unsigned i=0;i<sizeof(pixels);++i)assert(!pixels[i]);
    d.FullWddm=0;d.SourceVisible=1;
    assert(Ps4BlankLegacy(&d)==STATUS_SUCCESS && !held && restores==2 && writes==2 && !d.SourceVisible);
    puts("PASS legacy blank serializes copies and synchronized flips, preserves memory on unsafe or powered-down state");
    return 0;
}
