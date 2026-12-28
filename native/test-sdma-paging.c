// SPDX-License-Identifier: MIT
// Compile LvpPagingTest verbatim. No page can be reused or released while a
// timed-out engine still owns the source, destination and indirect buffer.
#include <assert.h>
#include <stdio.h>
#include <string.h>
typedef unsigned long ULONG;
typedef int NTSTATUS;
typedef struct { int SdmaRunning; } LVP_HW;
typedef struct { int allocated, mapped; } LVP_MEM;
#define _Inout_
#define FALSE 0
#define STATUS_SUCCESS 0
#define STATUS_IO_TIMEOUT (-1)
#define STATUS_DEVICE_DATA_ERROR (-2)
#define STATUS_INVALID_DEVICE_STATE (-3)
#define NT_SUCCESS(s) ((s)>=0)
#define RtlZeroMemory(p,n) memset(p,0,n)
#define GuardLog(...) ((void)0)
#define LVP_PAGING_BYTES 65536
#define LVP_GPU_PAGE_SIZE 4096
static int fault[2],runs,stops,inflight,freed,unmapped;
static NTSTATUS LvpMemAllocate(LVP_MEM* mem,ULONG size){
    assert(!mem->allocated && size);mem->allocated=1;return STATUS_SUCCESS;
}
static NTSTATUS LvpGartMap(LVP_HW* hw,LVP_MEM* mem){
    assert(hw && mem->allocated);mem->mapped=1;return STATUS_SUCCESS;
}
static NTSTATUS PagingRun(LVP_HW* hw,ULONG engine,LVP_MEM* source,LVP_MEM* target,LVP_MEM* ib){
    assert(!inflight && hw->SdmaRunning && engine==runs && engine<2);
    assert(source->mapped && target->mapped && ib->mapped);
    ++runs;inflight=fault[engine]==STATUS_IO_TIMEOUT;return fault[engine];
}
static void LvpSdmaStop(LVP_HW* hw,int removed){
    assert(!removed && inflight && !unmapped && !freed);
    hw->SdmaRunning=0;inflight=0;++stops;
}
static void LvpGartUnmap(LVP_HW* hw,LVP_MEM* mem){
    assert(hw && !inflight && mem->mapped);mem->mapped=0;++unmapped;
}
static void LvpMemFree(LVP_MEM* mem){
    assert(!inflight && !mem->mapped && mem->allocated);++freed;
}
#include "paging-test.inc"
int main(void){
    for(int a=0;a>=-2;--a)for(int b=0;b>=-2;--b){
        LVP_HW hw={1};
        runs=stops=inflight=freed=unmapped=0;fault[0]=a;fault[1]=b;
        NTSTATUS status=LvpPagingTest(&hw);
        assert(status==(a?a:b) && runs==(a?1:2));
        assert(stops==(status==STATUS_IO_TIMEOUT) && unmapped==3 && freed==3);
    }
    puts("PASS generated paging startup stops on the first failure and halts before timeout cleanup");
    return 0;
}
