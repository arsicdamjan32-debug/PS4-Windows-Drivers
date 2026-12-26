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
