// SPDX-License-Identifier: MIT
#pragma once
// Validate the complete visible extent before confirming a POST primary or
// submitting SDMA. The last row does not require trailing pitch padding.
enum { Ps4ScanReject, Ps4ScanDirect, Ps4ScanCopy };
static unsigned Ps4ScanoutPath(ULONGLONG base, ULONGLONG vram, ULONGLONG src,
                                ULONGLONG post, ULONGLONG mapped, ULONG width,
                                ULONG height, ULONG pitch, ULONG postPitch, BOOLEAN swap)
{
    ULONGLONG from, to;
    if (!width || !height || width >= 16384u || height >= 16384u || swap ||
        (src | post | pitch | postPitch) & 3u || pitch > 65536u || postPitch > 65536u ||
        pitch < width * 4u || postPitch < width * 4u || src < base || post < base ||
        !vram || base > ~(ULONGLONG)0 - (vram - 1u)) return Ps4ScanReject;
    from = (ULONGLONG)(height - 1u) * pitch + width * 4u;
    to = (ULONGLONG)(height - 1u) * postPitch + width * 4u;
    if (from > vram || to > vram || to > mapped || src - base > vram - from || post - base > vram - to)
        return Ps4ScanReject;
    if (src == post) return pitch == postPitch ? Ps4ScanDirect : Ps4ScanReject;
    // COPY_LINEAR_SUB_WINDOW has no memmove semantics.
    if (src < post ? post - src < from : src - post < to) return Ps4ScanReject;
    return Ps4ScanCopy;
}
