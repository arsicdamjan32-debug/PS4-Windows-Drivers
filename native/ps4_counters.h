// SPDX-License-Identifier: MIT
#pragma once
// Naturally aligned private counters. Never put interlocked fields into the
// packed wire buffer. Each counter is monotonic within one driver start.
typedef struct PS4_COUNTERS {
    volatile LONG64 Start100ns;
    volatile LONG64 VBlank, TimerTicks, PageFlips, FlipSkips;
    volatile LONG64 SdmaBlits, CopyBatches, CopyWaitUs, Sleeps, Signals, Timeouts;
    volatile LONG64 CpuBlits, Recoveries, DamageRects, CopyRects, CopyBytes;
    volatile LONG64 GfxSubmits, SdmaSubmits, PagingSubmits;
    volatile LONG EngineCaps;
} PS4_COUNTERS;
extern PS4_COUNTERS Ps4Stats;
