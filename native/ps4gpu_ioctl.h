// SPDX-License-Identifier: MIT
#pragma once
// WDDM D3DKMT_ESCAPE_DRIVERPRIVATE, Flags=0, 64-byte in/out buffer.
// CTL_CODE(0x8334,0x800,METHOD_BUFFERED,FILE_READ_ACCESS) is the inner opcode.
// No standalone NT device or pointer-bearing request. Windows x64 little endian.
#define IOCTL_PS4GPU_QUERY 0x83346000u
#define PS4GPU_ABI 1u
#define PS4GPU_PRESENTS 1u
#define PS4GPU_POWER 2u
#define PS4GPU_WDDM 4u
#define PS4GPU_WC 8u
#define PS4GPU_TEMPERATURE 16u
#define PS4GPU_VRAM_SIZE 32u
#define PS4GPU_IRQ 64u
#pragma pack(push,1)
typedef struct PS4GPU_QUERY {
    unsigned Code, Version, Bytes, Reserved;
    unsigned Caps, Pci, Power, Interrupt; // DEVICE_POWER_STATE, 0 unknown / 1 line / 2 MSI
    unsigned Width, Height, Pitch, Temperature; // bytes per row, tenths C
    unsigned long long Presents, VramBytes;
} PS4GPU_QUERY;
#pragma pack(pop)
typedef char PS4GPU_CHECK_SIZE[sizeof(PS4GPU_QUERY)==64?1:-1];
static inline int Ps4QueryValid(const PS4GPU_QUERY* q, unsigned size) {
    return q && size==sizeof(*q) && q->Code==IOCTL_PS4GPU_QUERY && q->Version==PS4GPU_ABI &&
        q->Bytes==size && !q->Reserved && !q->Caps && !q->Pci && !q->Power && !q->Interrupt &&
        !q->Width && !q->Height && !q->Pitch && !q->Temperature && !q->Presents && !q->VramBytes;
}

// Extended read-only diagnostic escape. ABI 1 stays byte-for-byte compatible.
// CTL_CODE(0x8334,0x801,METHOD_BUFFERED,FILE_READ_ACCESS), not a device object.
#include "ps4_probe.h"
#define IOCTL_PS4GPU_DIAGNOSTICS 0x83346004u
#define PS4GPU_ABI_DIAGNOSTICS 2u
#define PS4_DIAG_HANDOFF       0x01u
#define PS4_DIAG_DESKTOP       0x02u
#define PS4_DIAG_WDDM          0x04u
#define PS4_DIAG_SDMA          0x08u
#define PS4_DIAG_TRAP_WAIT     0x10u
#define PS4_DIAG_COPY_CLOSED   0x20u
#define PS4_DIAG_VALID_BITS    0x3fu
#pragma pack(push,1)
typedef struct PS4GPU_DIAGNOSTICS {
    PS4GPU_QUERY Base; // Code, Version and Bytes identify this complete structure.
    unsigned DiagnosticCaps;
    PS4GPU_PROBE Probe;
    // Interrupt time in 100 ns units. Discard deltas across a start or D-state change.
    unsigned long long Start100ns, Sample100ns;
    unsigned long long VBlank, TimerTicks, PageFlips, FlipSkips;
    unsigned long long SdmaBlits, CopyBatches, CopyWaitUs, Sleeps, Signals, Timeouts;
    unsigned long long CpuBlits, Recoveries, DamageRects, CopyRects, CopyBytes;
    unsigned long long GfxSubmits, SdmaSubmits, PagingSubmits;
} PS4GPU_DIAGNOSTICS;
#pragma pack(pop)
typedef char PS4GPU_DIAGNOSTICS_SIZE[sizeof(PS4GPU_DIAGNOSTICS)==256?1:-1];
static inline int Ps4DiagnosticsValid(const PS4GPU_DIAGNOSTICS* q, unsigned size) {
    if (!q || size!=sizeof(*q) || q->Base.Code!=IOCTL_PS4GPU_DIAGNOSTICS ||
        q->Base.Version!=PS4GPU_ABI_DIAGNOSTICS || q->Base.Bytes!=size) return 0;
    // Only the 12-byte prefix is an input. Include padding and reserved fields.
    const unsigned char* bytes=(const unsigned char*)q;
    for (unsigned i=12;i<size;++i) if (bytes[i]) return 0;
    return 1;
}
