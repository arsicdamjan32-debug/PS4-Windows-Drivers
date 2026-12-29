// SPDX-License-Identifier: MIT
// Consume packets from the actual generated submitters and ring writer.
// Register access, locks, GPU fetches and the IB payload are host simulations.
#include <assert.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>

typedef uint32_t ULONG;
typedef int32_t LONG, NTSTATUS;
typedef int64_t LONGLONG;
typedef uint64_t ULONGLONG;
typedef int BOOLEAN, KIRQL, KSPIN_LOCK;
#define _In_
#define _Inout_
#define _Out_
#define _In_reads_(n)
#define TRUE 1
#define FALSE 0
#define STATUS_SUCCESS 0
#define STATUS_DEVICE_NOT_READY (-1)
#define STATUS_DEVICE_BUSY (-2)
#define STATUS_INVALID_PARAMETER (-3)
#define RTL_NUMBER_OF(a) (sizeof(a) / sizeof((a)[0]))
#define InterlockedIncrement(p) (++*(p))
#define InterlockedIncrement64(p) (++*(p))
#define RtlCopyMemory(a,b,n) memcpy(a,b,n)
#define GuardLog(...) ((void)0)
#include "liverpool_pure.h"
#include "node0-config.inc"

typedef struct LVP_HW LVP_HW;
typedef struct {
    volatile ULONG *Data;
    ULONG Dwords, Wptr, AlignMask, Nop, Rptr, Commits;
    KSPIN_LOCK Lock;
    void (*SetWptr)(LVP_HW *, void *);
    ULONG (*GetRptr)(LVP_HW *, void *);
} LVP_RING;
typedef struct { void *Va; ULONGLONG Gpu; } LVP_MEM;
struct LVP_HW {
    LVP_RING Gfx, Sdma[2];
    LVP_MEM Node0Fence;
    BOOLEAN Node0Ready, GfxRunning, CopyOnSdma, SdmaRunning, Node0SdmaLast;
    ULONG Node0Seq;
    ULONGLONG Node0Root, CopyVmidRoot[14];
    ULONG CopyVmidSeq[14];
    LONG Node0Jobs, Node0Busy, Node0Chained, Node0SdmaBusy, Node0SdmaJobs, Node0SdmaDeferred;
    KSPIN_LOCK CopyLock;
    struct { ULONG After, Count, Vmid, Packet[16]; } CopyQueue[8];
    ULONG CopyHead, CopyCount, InjectGfxHang;
};
typedef struct { LVP_HW *LiverpoolHw; } BC250_DEVICE;
static struct { LONGLONG GfxSubmits, SdmaSubmits; } Ps4Stats;
static LONG g_FrameCopyClosed, unsafe_frame;
static ULONG registers[0x10000], register_writes, barriers, held_locks;

static LVP_HW *Hw(const BC250_DEVICE *device) { return device->LiverpoolHw; }
static BOOLEAN Ps4FrameCopyUnsafe(void) { return unsafe_frame; }
static void KeAcquireSpinLock(KSPIN_LOCK *lock, KIRQL *irql) {
    assert(!*lock); *lock = 1; *irql = (KIRQL)held_locks++;
}
static void KeReleaseSpinLock(KSPIN_LOCK *lock, KIRQL irql) {
    assert(*lock && held_locks == (ULONG)irql + 1); *lock = 0; --held_locks;
}
static void KeMemoryBarrier(void) { ++barriers; }
static void LvpWrite(LVP_HW *hw, ULONG reg, ULONG value) {
    assert(hw && reg < RTL_NUMBER_OF(registers));
    registers[reg] = value; ++register_writes;
}
static ULONG LvpRead(LVP_HW *hw, ULONG reg) {
    assert(hw && reg < RTL_NUMBER_OF(registers)); return registers[reg];
}
static void set_wptr(LVP_HW *hw, void *value) {
    LVP_RING *ring = value;
    assert(hw && ring->Lock && barriers && !(ring->Wptr & ring->AlignMask));
    ++ring->Commits;
}
static ULONG get_rptr(LVP_HW *hw, void *value) {
    assert(hw); return ((LVP_RING *)value)->Rptr;
}
#include "node0-functions.inc"

#define RING_WORDS 4096u
#define TASKS 4096u
static LVP_HW hw;
static BC250_DEVICE device;
static ULONG gfx_words[RING_WORDS], sdma_words[RING_WORDS], fence_words[1024];
static ULONG memory[3][64], expected[3];
typedef struct { ULONGLONG Root, Va; ULONG Seq, Value; BOOLEAN Copy, Executed; } TASK;
static TASK tasks[TASKS];
static ULONG task_count, ib_count, last_ib, final_fences, last_final;
static ULONG schedule = 0x43501;

static ULONG next_sequence(ULONG sequence) { return sequence == UINT32_MAX ? 1 : sequence + 1; }
static ULONG root_index(ULONGLONG root) {
    assert(root >= 4096 && root <= 3 * 4096 && !(root & 4095));
    return (ULONG)(root / 4096 - 1);
}
static ULONG root_register(ULONG vmid) {
    return vmid < 8 ? LVP_mmVM_CONTEXT0_PAGE_TABLE_BASE_ADDR + vmid :
        LVP_mmVM_CONTEXT8_PAGE_TABLE_BASE_ADDR + vmid - 8;
}
static ULONG ring_word(const LVP_RING *ring, ULONG offset) {
    return ring->Data[(ring->Rptr + offset) & (ring->Dwords - 1)];
}
static void write_fence(ULONGLONG address, ULONG value, BOOLEAN final) {
    assert(address == hw.Node0Fence.Gpu);
    assert((LONG)(value - fence_words[0]) >= 0);
    fence_words[0] = value;
    if (final) {
        assert(value == next_sequence(last_final));
        last_final = value; ++final_fences;
    }
}
static void execute_ib(ULONG vmid, ULONGLONG va, ULONG words, BOOLEAN copy) {
    ULONGLONG root = (ULONGLONG)registers[root_register(vmid)] << 12;
    TASK *task = NULL;
    for (ULONG i = 0; i < task_count; ++i)
        if (tasks[i].Root == root && tasks[i].Va == va && !tasks[i].Executed) { task = &tasks[i]; break; }
    assert(task && task->Copy == copy && words == 16);
    assert(task->Seq == next_sequence(last_ib));
    ULONG index = root_index(root);
    if (copy) {
        for (ULONG i = 0; i < 16; ++i) assert(memory[index][i] == task->Value);
        memcpy(memory[index] + 32, memory[index], 16 * sizeof(ULONG));
    } else {
        for (ULONG i = 0; i < 16; ++i) memory[index][i] = task->Value;
    }
    task->Executed = TRUE; last_ib = task->Seq; ++ib_count;
}

// Interpret only the packet kinds emitted by these complete submit paths.
// IBs contain deterministic host memory operations instead of GPU programs.
static BOOLEAN gfx_step(void) {
    LVP_RING *ring = &hw.Gfx;
    if (ring->Rptr == ring->Wptr) return FALSE;
    ULONG header = ring_word(ring, 0), count;
    if (header == LVP_GFX_NOP) count = 1;
    else {
        assert((header >> 30) == 3);
        count = ((header >> 16) & 0x3fff) + 2;
        switch ((header >> 8) & 255) {
        case LVP_PACKET3_WAIT_REG_MEM:
            assert(count == 7);
            if (ring_word(ring, 1) & (1u << 4)) {
                ULONGLONG address = ring_word(ring, 2) | ((ULONGLONG)ring_word(ring, 3) << 32);
                assert(address == hw.Node0Fence.Gpu || address == hw.Node0Fence.Gpu + 0x800);
                ULONG slot = (ULONG)(address - hw.Node0Fence.Gpu) / 4;
                if ((fence_words[slot] & ring_word(ring, 5)) != ring_word(ring, 4)) return FALSE;
            }
            break;
        case LVP_PACKET3_WRITE_DATA:
            assert(count == 5 && (ring_word(ring, 1) & (1u << 30)));
            LvpWrite(&hw, ring_word(ring, 2), ring_word(ring, 4)); break;
        case LVP_PACKET3_PFP_SYNC_ME:
            assert(count == 2); break;
        case LVP_PACKET3_INDIRECT_BUFFER:
            assert(count == 4);
            execute_ib(ring_word(ring, 3) >> 24,
                ring_word(ring, 1) | ((ULONGLONG)ring_word(ring, 2) << 32),
                ring_word(ring, 3) & 0xfffff, FALSE); break;
        case LVP_PACKET3_EVENT_WRITE_EOP:
            assert(count == 6);
            write_fence(ring_word(ring, 2) | ((ULONGLONG)(ring_word(ring, 3) & 0xffff) << 32),
                ring_word(ring, 4), ((ring_word(ring, 3) >> 24) & 3) != 0); break;
        default: assert(!"Unexpected GFX packet");
        }
    }
    ring->Rptr = (ring->Rptr + count) & (ring->Dwords - 1);
    return TRUE;
}
static BOOLEAN sdma_step(void) {
    LVP_RING *ring = &hw.Sdma[1];
    if (ring->Rptr == ring->Wptr) return FALSE;
    ULONG header = ring_word(ring, 0), count = 1;
    switch (header & 255) {
    case LVP_SDMA_OPCODE_NOP: break;
    case LVP_SDMA_OPCODE_INDIRECT_BUFFER:
        count = 4;
        assert(!((ring->Rptr + count) & 7));
        execute_ib((header >> 16) & 15,
            ring_word(ring, 1) | ((ULONGLONG)ring_word(ring, 2) << 32), ring_word(ring, 3), TRUE);
        break;
    case LVP_SDMA_OPCODE_FENCE:
        count = 4;
        write_fence(ring_word(ring, 1) | ((ULONGLONG)ring_word(ring, 2) << 32), ring_word(ring, 3), TRUE);
        break;
    case LVP_SDMA_OPCODE_TRAP: break;
    default: assert(!"Unexpected SDMA packet");
    }
    ring->Rptr = (ring->Rptr + count) & (ring->Dwords - 1);
    return TRUE;
}
static BOOLEAN tick(void) {
    // Let either engine run first or take a short uninterrupted burst. Pump
    // copies at every fence observation, as the submit and DPC paths do.
    BOOLEAN progress = FALSE;
    schedule = schedule * 1664525u + 1013904223u;
    for (ULONG i = 0, steps = ((schedule >> 8) & 3) + 1; i < steps; ++i) {
        if (schedule & 1) {
            progress |= sdma_step(); LvpCopyPump(&hw);
            progress |= gfx_step(); LvpCopyPump(&hw);
        } else {
            progress |= gfx_step(); LvpCopyPump(&hw);
            progress |= sdma_step(); LvpCopyPump(&hw);
        }
    }
    assert(!held_locks);
    return progress;
}
static void drain(void) {
    ULONG budget = 100000;
    while (hw.Gfx.Rptr != hw.Gfx.Wptr || hw.Sdma[1].Rptr != hw.Sdma[1].Wptr || hw.CopyCount) {
        assert(budget-- && tick());
    }
    assert(ib_count == task_count && final_fences == task_count && fence_words[0] == hw.Node0Seq);
}
static void reset(void) {
    assert(!held_locks);
    memset(&hw, 0, sizeof(hw)); memset(&Ps4Stats, 0, sizeof(Ps4Stats));
    memset(registers, 0, sizeof(registers)); memset(fence_words, 0, sizeof(fence_words));
    memset(memory, 0, sizeof(memory)); memset(expected, 0, sizeof(expected)); memset(tasks, 0, sizeof(tasks));
    task_count = ib_count = last_ib = final_fences = last_final = 0;
    register_writes = barriers = g_FrameCopyClosed = unsafe_frame = 0;
    schedule = 0x43501;
    hw.Node0Ready = hw.GfxRunning = hw.CopyOnSdma = hw.SdmaRunning = TRUE;
    hw.Node0Fence = (LVP_MEM){fence_words, 0x100000};
    hw.Gfx = (LVP_RING){.Data=gfx_words, .Dwords=RING_WORDS, .AlignMask=7, .Nop=LVP_GFX_NOP,
        .SetWptr=set_wptr, .GetRptr=get_rptr};
    hw.Sdma[1] = (LVP_RING){.Data=sdma_words, .Dwords=RING_WORDS, .AlignMask=15, .Nop=LVP_SDMA_NOP,
        .SetWptr=set_wptr, .GetRptr=get_rptr};
    for (ULONG i = 0; i < RING_WORDS; ++i) { gfx_words[i] = LVP_GFX_NOP; sdma_words[i] = LVP_SDMA_NOP; }
    device.LiverpoolHw = &hw;
}
static NTSTATUS submit(ULONG root, BOOLEAN copy, ULONG *seq) {
    assert(task_count < TASKS);
    ULONGLONG va = 0x2000 + (ULONGLONG)task_count * 0x100;
    ULONG previous = hw.Node0Seq, index = root_index(root);
    NTSTATUS status = Ps4Node0Submit(&device, root, va, 64, seq, copy ? 16 : 0);
    if (status == STATUS_SUCCESS) {
        assert(*seq == next_sequence(previous));
        ULONG value = copy ? expected[index] : task_count + 1;
        tasks[task_count++] = (TASK){root, va, *seq, value, copy, FALSE};
        if (!copy) expected[index] = value;
    } else assert(!*seq && hw.Node0Seq == previous);
    assert(!held_locks);
    return status;
}

static void mixed_roots(void) {
    ULONG seq;
    reset();
    assert(submit(4096, FALSE, &seq) == STATUS_SUCCESS && seq == 1);
    assert(submit(4096, FALSE, &seq) == STATUS_SUCCESS && !hw.Node0Chained);
    assert(submit(8192, FALSE, &seq) == STATUS_SUCCESS && hw.Node0Chained == 1);
    assert(submit(4096, TRUE, &seq) == STATUS_SUCCESS && hw.CopyCount == 1 && !hw.Sdma[1].Commits);
    assert(hw.CopyQueue[hw.CopyHead].After == 3);
    assert(submit(4096, FALSE, &seq) == STATUS_SUCCESS && hw.Node0Chained == 2);
    assert(submit(12288, TRUE, &seq) == STATUS_SUCCESS && hw.CopyCount == 2);
    assert(submit(8192, FALSE, &seq) == STATUS_SUCCESS && hw.Node0Chained == 3);
    drain();
    assert(Ps4Stats.GfxSubmits == 5 && Ps4Stats.SdmaSubmits == 2);
    assert(memory[0][32] == 2 && memory[2][32] == 0);
    puts("PASS complete GFX tails, mixed roots, deferred copies and cross-engine fence ordering");
}
static void ring_refusal(void) {
    ULONG seq, snapshot[RING_WORDS];
    reset();
    hw.Gfx.Rptr = 1; memcpy(snapshot, gfx_words, sizeof(snapshot));
    assert(submit(4096, FALSE, &seq) == STATUS_DEVICE_BUSY);
    assert(!hw.Gfx.Commits && !hw.Gfx.Wptr && !memcmp(snapshot, gfx_words, sizeof(snapshot)));
    hw.Gfx.Rptr = 0;
    assert(submit(4096, FALSE, &seq) == STATUS_SUCCESS && seq == 1); drain();
    reset(); hw.Sdma[1].Rptr = 1; memcpy(snapshot, sdma_words, sizeof(snapshot));
    assert(submit(4096, TRUE, &seq) == STATUS_DEVICE_BUSY);
    assert(!hw.CopyCount && !hw.Sdma[1].Commits && !hw.Sdma[1].Wptr && !memcmp(snapshot, sdma_words, sizeof(snapshot)));
    hw.Sdma[1].Rptr = 0;
    assert(submit(4096, TRUE, &seq) == STATUS_SUCCESS && seq == 1); drain();
    reset();
    assert(submit(4096, FALSE, &seq) == STATUS_SUCCESS);
    assert(submit(4096, TRUE, &seq) == STATUS_SUCCESS && hw.CopyCount == 1);
    hw.Sdma[1].Rptr = 1;
    while (fence_words[0] != 1) { assert(gfx_step()); LvpCopyPump(&hw); }
    assert(hw.CopyCount == 1 && !hw.Sdma[1].Commits && hw.Node0Seq == 2);
    hw.Sdma[1].Rptr = 0; LvpCopyPump(&hw);
    assert(!hw.CopyCount && hw.Sdma[1].Commits == 1); drain();
    puts("PASS full rings refuse without partial writes and deferred ring refusal preserves its pending copy");
}
static void queue_limit(void) {
    ULONG seq;
    reset(); assert(submit(4096, FALSE, &seq) == STATUS_SUCCESS);
    for (ULONG i = 0; i < RTL_NUMBER_OF(hw.CopyQueue); ++i)
        assert(submit((i % 3 + 1) * 4096, TRUE, &seq) == STATUS_SUCCESS);
    assert(hw.CopyCount == RTL_NUMBER_OF(hw.CopyQueue) && !hw.Sdma[1].Commits);
    assert(submit(4096, TRUE, &seq) == STATUS_DEVICE_BUSY && hw.Node0Seq == 9 && hw.CopyCount == 8);
    assert(submit(8192, FALSE, &seq) == STATUS_SUCCESS && seq == 10);
    drain();
    assert(Ps4Stats.SdmaSubmits == 8 && hw.Node0SdmaBusy == 1);
    puts("PASS deferred queue saturation, failed admission and later GFX fence progress");
}
static void vmid_retirement(void) {
    reset();
    for (ULONG i = 0; i < RTL_NUMBER_OF(hw.CopyVmidRoot); ++i) {
        hw.CopyVmidRoot[i] = (i + 1) * 4096; hw.CopyVmidSeq[i] = i + 1;
        registers[root_register(i + 2)] = i + 1;
    }
    assert(LvpCopyVmid(&hw, 0x20000, 0) == 0 && !register_writes);
    assert(LvpCopyVmid(&hw, 4096, 0) == 2 && !register_writes);
    assert(LvpCopyVmid(&hw, 0x20000, 1) == 2 && register_writes == 1);
    assert(registers[root_register(2)] == 0x20 && hw.CopyVmidRoot[0] == 0x20000);
    for (ULONG i = 0; i < RTL_NUMBER_OF(hw.CopyVmidSeq); ++i) hw.CopyVmidSeq[i] = 1;
    assert(LvpCopyVmid(&hw, 0x30000, UINT32_MAX - 1) == 0);
    assert(LvpCopyVmid(&hw, 0x30000, 1) == 2);
    puts("PASS VMID reuse waits for retirement, preserves a live matching root and handles wrap comparisons");
}
static void wrap_and_closure(void) {
    ULONG seq, value;
    reset();
    hw.Gfx.Wptr = hw.Gfx.Rptr = RING_WORDS - 16;
    hw.Sdma[1].Wptr = hw.Sdma[1].Rptr = RING_WORDS - 16;
    hw.Node0Seq = fence_words[0] = last_ib = last_final = UINT32_MAX - 1;
    assert(submit(4096, FALSE, &seq) == STATUS_SUCCESS && seq == UINT32_MAX);
    assert(submit(4096, TRUE, &seq) == STATUS_SUCCESS && seq == 1 && hw.CopyCount == 1);
    assert(submit(8192, FALSE, &seq) == STATUS_SUCCESS && seq == 2);
    drain();
    assert(LiverpoolNode0Fence(&device, &value) && value == 2);
    reset(); unsafe_frame = 1;
    assert(submit(4096, FALSE, &seq) == STATUS_DEVICE_NOT_READY);
    assert(submit(4096, TRUE, &seq) == STATUS_DEVICE_NOT_READY);
    unsafe_frame = 0; g_FrameCopyClosed = 1;
    assert(submit(4096, TRUE, &seq) == STATUS_DEVICE_NOT_READY);
    assert(submit(4096, FALSE, &seq) == STATUS_SUCCESS); drain();
    puts("PASS ring wrap, nonzero sequence wrap, fence query and admission closure");
}
static void interleaving_stress(void) {
    ULONG seq, random = 0x81432;
    reset();
    for (ULONG i = 0; i < 1000; ++i) {
        random = random * 1664525u + 1013904223u;
        ULONG root = ((random >> 16) % 3 + 1) * 4096;
        BOOLEAN copy = (random & 7) < 4;
        while (submit(root, copy, &seq) == STATUS_DEVICE_BUSY) assert(tick());
        for (ULONG steps = (random >> 24) & 15; steps; --steps) tick();
    }
    drain();
    assert(task_count == 1000);
    puts("PASS 1000 deterministic mixed-root GFX/SDMA submissions with actual ring backpressure");
}
int main(void) {
    mixed_roots(); ring_refusal(); queue_limit(); vmid_retirement(); wrap_and_closure(); interleaving_stress();
    return 0;
}
