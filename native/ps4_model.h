// SPDX-License-Identifier: MIT
#pragma once
#include "liverpool_pure.h"

static __inline int Ps4Liverpool(LVP_U32 pci)
{
    return pci == 0x99201002u || pci == 0x99221002u || pci == 0x99231002u;
}

// The full WDDM path currently supplies only the firmware 1080p timing.
static __inline int Ps4FullTiming(unsigned width, unsigned height, unsigned hTotal, unsigned vTotal)
{
    return width == 1920 && height == 1080 && hTotal == 2200 && vTotal == 1125;
}

// Eight RBs and nine active CUs per shader engine. Each fuse mask spans ten slots.
static __inline int Ps4ProTopology(unsigned long rb, const unsigned long *masks)
{
    unsigned i;
    if (rb != 0xffu || !masks) return 0;
    for (i=0; i<4; ++i) {
        unsigned long off = 0x3ffu ^ masks[i];
        if (!off || (off & (off-1)) || (off & ~0x3ffu)) return 0;
    }
    return 1;
}

// Guard the end before mapping the framebuffer. Compare ranges by distance
// so a malformed memory descriptor cannot wrap an end address.
static __inline int Ps4FrameRange(unsigned long long start, unsigned long long bytes)
{
    return start != 0 && start <= 0x7fffffffffffffffULL && bytes != 0 && bytes <= 0x7fffffffffffffffULL-start;
}

static __inline int Ps4FrameOverlap(unsigned long long start, unsigned long long bytes,
                                    unsigned long long base, unsigned long long length)
{
    if (!length || !bytes) return 0;
    return start >= base ? start-base < length : base-start < bytes;
}

// phase4/gpu.c maps CPU 4 GiB to MC 60 GiB. The inclusive end is in 16 MiB units.
static __inline int Ps4Reservation(LVP_U32 location, LVP_U32 offset, LVP_U32 memMiB)
{
    return offset == 0x400u && (location & 0xffffu) == 0xf00u &&
           memMiB >= 256 && memMiB <= 4096 && !(memMiB & (memMiB - 1u)) &&
           (location >> 16) + 1u == 0xf00u + memMiB / 16u;
}

// A missing field can be recovered only if every supplied field agrees with DCE8.
static __inline int Ps4CompatiblePost(unsigned long long cpu, LVP_U32 width, LVP_U32 height,
                                     LVP_U32 stride, LVP_U32 activeStride)
{
    return (!cpu || cpu == 0x100000000ULL) && (!width || width == 1920u) &&
           (!height || height == 1080u) && (!stride || stride == activeStride);
}

// Only recover the linear GOP surface at the base of the phase4 VRAM reservation.
// The end in MC_VM_FB_LOCATION is inclusive, in units of 16 MiB.
static __inline int Ps4GopSurface(LVP_U32 location, LVP_U32 offset, unsigned long long surface,
                                 LVP_U32 control, LVP_U32 pitch, LVP_U32 width, LVP_U32 height)
{
    const unsigned long long limit = ((unsigned long long)(location >> 16) + 1) << 24;
    return (location & 0xffffu) == 0xf00u && offset == 0x400u && surface == 0xf00000000ULL &&
           control == 2 && width == 1920 && height == 1080 && pitch >= width && pitch <= 2048 &&
           surface + 4ULL * pitch * height <= limit;
}

// Shared by the Windows miniport and panel. Validate the EDK II PS4F envelope,
// each AMD v1 header and each model's microcode sizes before using any image.
// This is a structural check only. It does not authenticate the firmware.
static __inline int Ps4CheckStore(const unsigned char *p, LVP_U32 n, LVP_U32 pci)
{
    static const LVP_U32 sizes[8] = {16768,16768,8576,16768,16768,6144,4200,4200};
    const unsigned char *store;
    LVP_U32 i,j,sum=0,total;
    if (!Ps4Liverpool(pci) && pci != 0x99241002u) return 1;
    if (!p || n < 116 || n > 36 + 262144 || LvpLe32(p)!=0x46345350u || LvpLe32(p+4)!=n || p[8]!=1) return 2;
    for (i=0;i<n;i++) sum+=p[i];
    if ((sum & 255)!=0) return 3;
    for (i=0;i<14;i++) if (p[10+i] != (unsigned char)"PS4UEFPS4GPUFW"[i]) return 4;
    store=p+36;
    for (i=0;i<8;i++) if (store[i]!=p[16+i]) return 5;
    total=LvpLe32(store+12);
    if (LvpLe32(store+8)!=1 || total!=n-36) return 6;
    for (i=0;i<8;i++) {
        const LVP_U32 off=LvpLe32(store+16+8*i), size=LvpLe32(store+20+8*i);
        const LVP_U32 expected=(pci==0x99241002u && i==5) ? 8192 : sizes[i];
        LVP_FW_INFO info;
        if (off<80 || (off&3) || off>total || size>total-off) return 10+i;
        for (j=0;j<i;j++) {
            LVP_U32 base=LvpLe32(store+16+8*j), bytes=LvpLe32(store+20+8*j);
            if (off<base+bytes && base<off+size) return 20+i;
        }
        if (size!=expected+256) return 30+i;
        if (LvpFwParse(store+off,size,LvpFwKind(i),&info)!=0 || info.Offset!=256 || info.Words!=expected/4 ||
            info.IpMajor!=(i<6?7u:2u) || info.IpMinor!=(i<6?2u:1u)) return 40+i;
    }
    return 0;
}
