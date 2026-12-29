// SPDX-License-Identifier: MIT
// teardown.inc contains unmodified functions extracted from the generated driver.
// Model MMIO and allocation boundaries to detect release while an engine can use memory.
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "liverpool_regs.h"

#define _In_
#define _Inout_
#define TRUE 1
#define FALSE 0
#define LVP_TAG 0
typedef int BOOLEAN;
typedef unsigned ULONG;
typedef size_t ULONG_PTR;
typedef void* PVOID;
typedef struct { void* Va; int Mapped; } LVP_MEM;
typedef struct { LVP_MEM Mem; } LVP_RING;
typedef struct {
    void* Mmio;
    size_t MmioBytes;
    int DeferredPending, CpTouched, RlcTouched, GfxRunning;
    int SdmaTouched, SdmaRunning, PagingStarted, Node0Ready, Reached;
    void* PagingScratch;
    volatile ULONG* WbData;
    LVP_RING Gfx, Sdma[2];
    LVP_MEM Wb, Node0Fence, PagingIb, PagingFence;
} LVP_HW;

static ULONG registers[0x10000];
static LVP_HW* active;
static unsigned releases, unmaps, mmioUnmaps, ucodeFrees, vmStops, ihStops, gartStops;
static const ULONG cpHalt = LVP_CP_ME_CNTL_ME_HALT |
    LVP_CP_ME_CNTL_PFP_HALT | LVP_CP_ME_CNTL_CE_HALT;

static int cpActive(void)
{
    return (registers[LVP_mmCP_ME_CNTL] & cpHalt) != cpHalt;
}

static int sdmaActive(void)
{
    return !(registers[LVP_mmSDMA0_F32_CNTL] & LVP_SDMA_F32_CNTL_HALT) ||
        !(registers[LVP_mmSDMA0_F32_CNTL + LVP_SDMA1_REGISTER_OFFSET] & LVP_SDMA_F32_CNTL_HALT);
}

static ULONG LvpRead(const LVP_HW* hw, ULONG reg)
{
    assert(hw->Mmio && reg < sizeof(registers) / sizeof(registers[0]));
    return registers[reg];
}

static void LvpWrite(const LVP_HW* hw, ULONG reg, ULONG value)
{
    assert(hw->Mmio && reg < sizeof(registers) / sizeof(registers[0]));
    registers[reg] = value;
}

static void consumersStopped(const LVP_HW* hw, const LVP_MEM* mem)
{
    if (!mem->Va) return;
    // Node 0 can submit GFX waits/completion writes and SDMA fences to this page.
    if (mem == &hw->Node0Fence)
        assert(!cpActive() && !sdmaActive() &&
               "Node0Fence released before the graphics and SDMA halt writes");
    if (mem == &hw->Wb || mem == &hw->Gfx.Mem)
        assert(!cpActive() && "Graphics storage released before CP halt");
    if (mem == &hw->PagingIb || mem == &hw->PagingFence ||
        mem == &hw->Sdma[0].Mem || mem == &hw->Sdma[1].Mem)
        assert(!sdmaActive() && "SDMA storage released before halt");
}

static void LvpGartUnmap(LVP_HW* hw, LVP_MEM* mem)
{
    consumersStopped(hw, mem);
    if (mem->Mapped) ++unmaps;
    mem->Mapped = FALSE;
}

static void LvpMemFree(LVP_MEM* mem)
{
    consumersStopped(active, mem);
    assert(!mem->Mapped);
    if (mem->Va) { free(mem->Va); ++releases; }
    memset(mem, 0, sizeof(*mem));
}

static void LvpRingDestroy(LVP_HW* hw, LVP_RING* ring)
{
    LvpGartUnmap(hw, &ring->Mem);
    LvpMemFree(&ring->Mem);
}

static void ExFreePoolWithTag(void* memory, ULONG tag)
{
    (void)tag;
    free(memory);
    ++releases;
}

static int WaitForRlcSerdes(LVP_HW* hw) { (void)hw; return TRUE; }
#define GuardLog(...) ((void)0)
static void LvpVmStop(LVP_HW* hw, BOOLEAN quiet)
{
    (void)hw; (void)quiet;
    assert(!cpActive());
    ++vmStops;
}
static void LvpIhStop(LVP_HW* hw, BOOLEAN quiet)
{
    (void)hw; (void)quiet;
    assert(!cpActive() && !sdmaActive());
    ++ihStops;
}
static void LvpGartDisable(LVP_HW* hw, BOOLEAN quiet)
{
    (void)hw; (void)quiet;
    assert(!cpActive() && !sdmaActive());
    ++gartStops;
}
static void LvpUcodeFree(LVP_HW* hw) { (void)hw; ++ucodeFrees; }
static void MmUnmapIoSpace(PVOID mmio, size_t bytes)
{
    assert(mmio && bytes && !cpActive() && !sdmaActive());
    ++mmioUnmaps;
}

#include "teardown.inc"

static void allocate(LVP_MEM* mem)
{
    mem->Va = malloc(16);
    assert(mem->Va);
    mem->Mapped = TRUE;
}

static void setup(LVP_HW* hw, unsigned stage)
{
    memset(hw, 0, sizeof(*hw));
    memset(registers, 0, sizeof(registers));
    releases = unmaps = mmioUnmaps = ucodeFrees = vmStops = ihStops = gartStops = 0;
    active = hw;
    hw->Mmio = registers;
    hw->MmioBytes = sizeof(registers);
    hw->Reached = (int)stage;
    hw->DeferredPending = TRUE;
    registers[LVP_mmCP_ME_CNTL] = cpHalt;
    registers[LVP_mmSDMA0_F32_CNTL] = LVP_SDMA_F32_CNTL_HALT;
    registers[LVP_mmSDMA0_F32_CNTL + LVP_SDMA1_REGISTER_OFFSET] = LVP_SDMA_F32_CNTL_HALT;
    if (stage >= 1) {
        // CpTouched also covers a graphics start which failed before GfxRunning.
        hw->CpTouched = hw->RlcTouched = TRUE;
        hw->GfxRunning = stage >= 2;
        registers[LVP_mmCP_ME_CNTL] = 0;
        allocate(&hw->Gfx.Mem);
        allocate(&hw->Wb);
        hw->WbData = hw->Wb.Va;
    }
    if (stage >= 2) {
        hw->SdmaTouched = TRUE;
        hw->SdmaRunning = stage >= 3;
        registers[LVP_mmSDMA0_F32_CNTL] = 0;
        registers[LVP_mmSDMA0_F32_CNTL + LVP_SDMA1_REGISTER_OFFSET] = 0;
        allocate(&hw->Sdma[0].Mem);
        allocate(&hw->Sdma[1].Mem);
    }
    if (stage >= 3) {
        // A pending node 0 packet still references this fence after a drain timeout.
        allocate(&hw->Node0Fence);
        allocate(&hw->PagingIb);
        allocate(&hw->PagingFence);
        hw->PagingScratch = malloc(16);
        assert(hw->PagingScratch);
        hw->PagingStarted = hw->Node0Ready = stage >= 4;
    }
}

static void normalStop(unsigned stage)
{
    LVP_HW hw;
    const unsigned allocations[] = {0, 2, 4, 8, 8};
    setup(&hw, stage);
    Teardown(&hw, FALSE);
    assert(!cpActive() && !sdmaActive());
    assert(!hw.Mmio && !hw.Reached && !hw.DeferredPending && !hw.WbData);
    assert(!hw.GfxRunning && !hw.SdmaRunning && !hw.CpTouched && !hw.SdmaTouched);
    assert(!hw.PagingStarted && !hw.Node0Ready && !hw.PagingScratch && !hw.Node0Fence.Va);
    assert(releases == allocations[stage]);
    assert(unmaps == allocations[stage] - (stage >= 3));
    assert(mmioUnmaps == 1 && ucodeFrees == 1 && vmStops == 1 && ihStops == 1 && gartStops == 1);
    Teardown(&hw, FALSE);
    assert(releases == allocations[stage] && mmioUnmaps == 1);
}

int main(void)
{
    // Put the pending-fence case first so the previous release ordering fails here.
    normalStop(4);
    for (unsigned stage = 0; stage < 4; ++stage) normalStop(stage);
    LVP_HW hw;
    setup(&hw, 4);
    void* fence = hw.Node0Fence.Va;
    void* wb = hw.Wb.Va;
    Teardown(&hw, TRUE);
    assert(!cpActive() && !sdmaActive());
    assert(!releases && !unmaps && !mmioUnmaps && !ucodeFrees);
    assert(hw.Mmio && hw.Reached == 4 && hw.Node0Fence.Va == fence && hw.Wb.Va == wb);
    assert(hw.Node0Fence.Mapped && hw.PagingStarted && hw.Node0Ready && hw.PagingScratch);
    Teardown(&hw, FALSE);
    assert(releases == 8 && unmaps == 7 && mmioUnmaps == 1);
    puts("PASS pending node 0 fence lifetime, partial startup cleanup, repeated stop and quiet memory retention");
    return 0;
}
