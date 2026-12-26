// Host-only tests exercise the real startup writer with mocked Windows calls.
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "ps4_model.h"
typedef unsigned int ULONG;
typedef unsigned long long ULONGLONG;
typedef unsigned char BOOLEAN;
typedef int NTSTATUS, HANDLE, UNICODE_STRING;
typedef struct { long long QuadPart; } LARGE_INTEGER;
typedef struct { LARGE_INTEGER BaseAddress, NumberOfBytes; } RANGE, *PPHYSICAL_MEMORY_RANGE;
typedef struct { ULONG Level, Reached; } LVP_HW;
typedef struct {
    struct { LARGE_INTEGER PhysicAddress; ULONG Width,Height,Pitch; } Post;
    LVP_HW *LiverpoolHw;
    ULONG FullWddm, PhysicalDeviceObject, PciId;
} BC250_DEVICE;
#define NT_SUCCESS(s) ((s)>=0)
#define STATUS_SUCCESS 0
#define STATUS_DEVICE_CONFIGURATION_ERROR -1
#define STATUS_INSUFFICIENT_RESOURCES -2
#define STATUS_CONFLICTING_ADDRESSES -3
#define PASSIVE_LEVEL 0
#define RtlCopyMemory memcpy
#define RtlZeroMemory(d,n) memset(d,0,n)
static int irql,unavailable,writes,freed;
static ULONG result[18];
static RANGE ram[3];
#define KeGetCurrentIrql() irql
#define MmGetPhysicalMemoryRanges() (unavailable ? NULL : ram)
#define ExFreePool(p) (++freed)
#define KeQuerySystemTime(p) ((p)->QuadPart=134112000000000000LL)
#define IoOpenDeviceRegistryKey(a,b,c,k) (*(k)=1,unavailable?-1:0)
#define RtlInitUnicodeString(p,n) (*(p)=1)
#define ZwSetValueKey(k,n,x,t,d,size) (assert((size)==sizeof(result)),++writes,memcpy(result,d,size))
#define ZwClose(k) ((void)(k))
#define PS4_START_IMPLEMENTATION
#include "ps4_start.h"
int main(void){
    LVP_HW hw={0,0};
    BC250_DEVICE dev={{{0x100000000LL},1920,1080,7680},&hw,0,1,0x99241002u};
    assert(Ps4CheckFramebuffer(&dev)==STATUS_DEVICE_CONFIGURATION_ERROR);
    ram[0].NumberOfBytes.QuadPart=0x100000000LL;
    ram[1].BaseAddress.QuadPart=0x100000000LL+7680*1080;
    ram[1].NumberOfBytes.QuadPart=4096;
    assert(Ps4CheckFramebuffer(&dev)==0);
    ram[1].BaseAddress.QuadPart--;
    assert(Ps4CheckFramebuffer(&dev)==STATUS_CONFLICTING_ADDRESSES && freed==3);
    unavailable=1;assert(Ps4CheckFramebuffer(&dev)==STATUS_INSUFFICIENT_RESOURCES);
    Ps4RecordStart(&dev,Ps4Starting,0);assert(!writes);
    unavailable=0;irql=2;Ps4RecordStart(&dev,Ps4Started,0);assert(!writes);
    irql=0;Ps4RecordStart(&dev,Ps4Starting,0);assert(result[2]==1 && !Ps4DisplayStats.Collect);
    Ps4RecordStart(&dev,Ps4Started,0);assert(Ps4DisplayStats.Collect && result[2]==2);
    Ps4DisplayStats.Frames=581;Ps4DisplayStats.Regions=1020;Ps4DisplayStats.Copies=724;
    Ps4DisplayStats.Bytes=0x100000004ULL;
    Ps4RecordStart(&dev,Ps4Presented,0);
    assert(!Ps4DisplayStats.Collect && result[1]==dev.PciId && result[2]==3 && !result[4]);
    assert(result[5]==1920 && result[7]==7680 && result[10]==581 && result[12]==1020);
    assert(result[14]==724 && result[16]==4 && result[17]==1);
    FILE *file=fopen("ps4-start.bin","wb");assert(file && fwrite(result,sizeof(result),1,file)==1);fclose(file);
    Ps4RecordStart(&dev,Ps4Stopped,0);assert(result[2]==5);
    dev.PciId=0x99231002u;hw.Level=7;hw.Reached=7;
    Ps4RecordStart(&dev,Ps4Starting,0);assert(!result[10] && !result[17]);
    Ps4RecordStart(&dev,Ps4Started,0);assert(result[4]==7);
    dev.FullWddm=1;Ps4RecordStart(&dev,Ps4Started,0);assert(result[4]==8 && !Ps4DisplayStats.Collect);
    Ps4RecordStart(&dev,Ps4GuardFailed,-1);assert(result[2]==6 && result[3]==0xffffffffu);
    Ps4RecordStart(&dev,Ps4Failed,-3);assert(result[2]==4 && !result[4]);
    puts("PASS mocked framebuffer ownership and driver startup record lifecycle");
    return 0;
}
