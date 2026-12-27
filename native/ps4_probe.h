// SPDX-License-Identifier: MIT
#pragma once
// A pass bit means evidence was available at StartDevice. No physical
// addresses, BAR contents, registry paths, firmware or user data are exported.
#define PS4_PROBE_BAR          0x0001u
#define PS4_PROBE_MAPPED       0x0002u
#define PS4_PROBE_MEMORY       0x0004u
#define PS4_PROBE_ORIGIN       0x0008u
#define PS4_PROBE_LAYOUT       0x0010u
#define PS4_PROBE_SCANOUT      0x0020u
#define PS4_PROBE_TIMING       0x0040u
#define PS4_PROBE_POST         0x0080u
#define PS4_PROBE_MSI          0x0100u
#define PS4_PROBE_RAM_CLEAR    0x0200u
#define PS4_PROBE_WC           0x0400u
#define PS4_PROBE_ADOPTED      0x0800u
#define PS4_PROBE_MIXED_IRQ    0x1000u
#define PS4_PROBE_VALID_BITS   0x1fffu
#define PS4_PROBE_MAGIC        0x50534801u
#pragma pack(push,1)
typedef struct PS4GPU_PROBE {
    unsigned Checks, BarBytes, ReservationMiB, HTotal, VTotal, ScanoutPitch, ProbeStatus;
} PS4GPU_PROBE;
#pragma pack(pop)
typedef char PS4GPU_PROBE_SIZE[sizeof(PS4GPU_PROBE)==28?1:-1];

extern PS4GPU_PROBE Ps4Probe;
