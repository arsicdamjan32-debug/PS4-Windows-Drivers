// SPDX-License-Identifier: MIT
#pragma once
// A single frame slot is protected by g_FrameCopyMutex. SDMA1 already emits
// FENCE + TRAP (liverpool_pure.h) and CopyPathTest enables its trap. Never
// complete a job from the interrupt alone. SDMA0 shares that interrupt.
static KEVENT Ps4FrameWake;
static volatile LONG Ps4FrameWaiting;
static ULONG Ps4FrameMisses;
static volatile LONG64 Ps4FrameWaits, Ps4FrameSignals, Ps4FrameTimeouts, Ps4FrameWaitUs;

_IRQL_requires_(PASSIVE_LEVEL)
static void Ps4FrameReset(void)
{
    KeInitializeEvent(&Ps4FrameWake, SynchronizationEvent, FALSE);
    InterlockedExchange(&Ps4FrameWaiting, 0);
    Ps4FrameMisses = 0;
    InterlockedExchange64(&Ps4FrameWaits, 0);
    InterlockedExchange64(&Ps4FrameSignals, 0);
    InterlockedExchange64(&Ps4FrameTimeouts, 0);
    InterlockedExchange64(&Ps4FrameWaitUs, 0);
}

// Called after LvpIhDrain released IhLock. No MMIO, ring access or logging.
_IRQL_requires_max_(DISPATCH_LEVEL)
void Ps4FrameSignal(void)
{
    if (Ps4FrameWaiting) KeSetEvent(&Ps4FrameWake, IO_NO_INCREMENT, FALSE);
}

static ULONGLONG Ps4Now100ns(void)
{
    ULONGLONG qpc;
    return KeQueryInterruptTimePrecise(&qpc);
}

// A fast mutex raises PASSIVE to APC_LEVEL. Kernel-mode, non-alertable waits
// are valid there. Check the real write-back after every wake, including a
// timeout, and bound the fallback even if the clock stops advancing.
_IRQL_requires_max_(APC_LEVEL)
static BOOLEAN Ps4WaitForFrame(volatile ULONG* Slot, ULONG Sequence, BOOLEAN Traps, ULONG* Waited)
{
    const ULONGLONG start = Ps4Now100ns();
    const ULONGLONG limit = (ULONGLONG)LVP_FRAME_COPY_POLL_US * 10u;
    const ULONG spin = Traps && Ps4FrameMisses < 2u ? 24u : 500u;
    ULONG us, timeouts = 0, wakes = 0;
    ULONGLONG elapsed;
    BOOLEAN armed = FALSE, signalled = FALSE, done;
    for (us = 0; us < spin && *Slot != Sequence; us += 2u) KeStallExecutionProcessor(2);
    if (*Slot != Sequence) {
        LARGE_INTEGER tick;
        InterlockedIncrement64(&Ps4FrameWaits);
        KeClearEvent(&Ps4FrameWake);
        InterlockedExchange(&Ps4FrameWaiting, 1);
        armed = TRUE;
        // Recheck after arming. A trap before the clear is harmless.
        while (*Slot != Sequence && timeouts < LVP_FRAME_COPY_POLL_US / 1000u && wakes < 8192u) {
            elapsed = Ps4Now100ns() - start;
            if (elapsed >= limit) break;
            tick.QuadPart = -(LONGLONG)(limit - elapsed < 10000u ? limit - elapsed : 10000u);
            if (KeWaitForSingleObject(&Ps4FrameWake, Executive, KernelMode, FALSE, &tick) == STATUS_SUCCESS) {
                ++wakes;
                if (*Slot == Sequence) signalled = TRUE;
            } else ++timeouts;
        }
        InterlockedExchange(&Ps4FrameWaiting, 0);
    }
    done = *Slot == Sequence;
    if (done) KeMemoryBarrier();
    elapsed = (Ps4Now100ns() - start) / 10u;
    *Waited = elapsed > 0x7fffffffu ? 0x7fffffffu : (ULONG)elapsed;
    InterlockedAdd64(&Ps4FrameWaitUs, *Waited);
    if (!done) InterlockedIncrement64(&Ps4FrameTimeouts);
    else if (armed && signalled) {
        Ps4FrameMisses = 0;
        InterlockedIncrement64(&Ps4FrameSignals);
    } else if (armed && timeouts && Ps4FrameMisses < 2u) ++Ps4FrameMisses;
    return done;
}
