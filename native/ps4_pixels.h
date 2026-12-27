// SPDX-License-Identifier: MIT
#pragma once
// CPU writes to the linear firmware surface. The private kernel CRT uses
// rep movsb even for an 8 MiB frame. Issue full-width, sequential stores for
// aligned WC rows. Never read the destination or touch pitch padding. Avoid
// SIMD state in kernel mode. Callers check both extents and own the surface.
static __inline void Ps4CopyPixels(UCHAR *dst, const UCHAR *src, SIZE_T bytes, int wc)
{
    // Odd x offsets on a 32-bpp desktop move both row pointers four bytes
    // off the 64-bit boundary. Copy the leading pixel once, then use the
    // aligned WC path. Never assume an unaligned source is safe to widen.
    if (wc && bytes >= 68 && ((SIZE_T)dst & 7u)==4 && ((SIZE_T)src & 7u)==4) {
        *(volatile ULONG*)dst=*(const ULONG*)src;
        dst+=4; src+=4; bytes-=4;
    }
    if (wc && bytes >= 64 && !(((SIZE_T)dst | (SIZE_T)src) & 7u)) {
        volatile ULONGLONG *out = (volatile ULONGLONG *)dst;
        const ULONGLONG *in = (const ULONGLONG *)src;
        do {
            out[0]=in[0]; out[1]=in[1]; out[2]=in[2]; out[3]=in[3];
            out[4]=in[4]; out[5]=in[5]; out[6]=in[6]; out[7]=in[7];
            in+=8; out+=8; bytes-=64;
        } while (bytes >= 64);
        if (!bytes) return;
        dst=(UCHAR *)out;
        src=(const UCHAR *)in;
    }
    // Short dirty rows, tails and rows with different 64-bit phases still
    // have whole, aligned pixels. Avoid the byte-copy CRT on WC mappings.
    if (wc && !(((SIZE_T)dst | (SIZE_T)src) & 3u)) {
        while (bytes >= 4) {
            *(volatile ULONG*)dst=*(const ULONG*)src;
            dst+=4; src+=4; bytes-=4;
        }
        if (!bytes) return;
    }
    RtlCopyMemory(dst,src,bytes);
}
