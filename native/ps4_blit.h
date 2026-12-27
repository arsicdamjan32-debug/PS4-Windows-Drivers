// SPDX-License-Identifier: MIT
#pragma once
// Internal to the WDDM miniport. No input packet stream or addresses from a
// private escape. Addresses are physical bases resolved by the blit owner.
typedef struct _PS4_BLIT_SURFACE {
    ULONGLONG Physical, Length;
    ULONG Width, Height, Pitch;
} PS4_BLIT_SURFACE;

_IRQL_requires_(PASSIVE_LEVEL)
BOOLEAN Ps4SdmaBlit(BC250_DEVICE* Device, const PS4_BLIT_SURFACE* Source, const PS4_BLIT_SURFACE* Target,
                    const PS4_BLIT_SURFACE* Mirror, const RECT* Src, const RECT* Dst,
                    const RECT* Damage, ULONG Count, ULONG* Rows);

#ifdef PS4_BLIT_IMPLEMENTATION
// CIK SDMA 2 COPY_LINEAR_SUB_WINDOW. Same emitter and fence as LiverpoolRectCopy.
// At most 104 dwords plus a fence, smaller than the 16-row linear path.
#define PS4_BLIT_WINDOWS 8u
#define PS4_BLIT_WORDS 13u
static BOOLEAN Ps4BlitMc(const BC250_DEVICE* Device, const PS4_BLIT_SURFACE* S, ULONGLONG* Mc)
{
    const ULONGLONG base = (ULONGLONG)Device->VramPhysical.QuadPart;
    if (!S->Width || S->Width >= 16384u || !S->Height || S->Height >= 16384u ||
        S->Pitch < S->Width * 4u || S->Pitch > 65536u || ((S->Pitch | S->Physical) & 3u) ||
        S->Length < (ULONGLONG)(S->Height - 1u) * S->Pitch + S->Width * 4u ||
        S->Length > Device->VramLength || S->Physical < base ||
        S->Physical - base > Device->VramLength - S->Length ||
        S->Physical - base > ~(ULONGLONG)0 - Device->VramMcBase) return FALSE;
    *Mc = Device->VramMcBase + (S->Physical - base);
    return !(*Mc & 3u) && Ps4CopyRange(Device, *Mc, S->Pitch, S->Width * 4u, S->Height);
}

static BOOLEAN Ps4Separate(const PS4_BLIT_SURFACE* A, const PS4_BLIT_SURFACE* B)
{
    return A->Physical <= B->Physical ? B->Physical - A->Physical >= A->Length :
                                       A->Physical - B->Physical >= B->Length;
}

// Build packets outside the lock. The flip worker can make progress between
// batches. Only the SDMA1 write-back slot and submit-to-fence need exclusion.
static BOOLEAN Ps4SubmitWindows(LVP_HW* HwState, ULONG* Packet, ULONG Words, ULONG* Waited)
{
    BOOLEAN ok;
    ExAcquireFastMutex(&g_FrameCopyMutex);
    ok = !g_FrameCopyClosed && HwState->PagingStarted && HwState->SdmaRunning && HwState->Mmio &&
         LvpFrameCopyBatch(HwState, Packet, Words, Waited);
    ExReleaseFastMutex(&g_FrameCopyMutex);
    return ok;
}

// The source and destination have equal extents. Clip at both boundaries
// using wide deltas, even if one coordinate is LONG_MIN. Never widen damage
// to pitch padding, intervening scanlines or another application's pixels.
static BOOLEAN Ps4ClipDamage(RECT* R, const RECT* Dst, const PS4_BLIT_SURFACE* To,
                             const PS4_BLIT_SURFACE* From, LONGLONG X, LONGLONG Y)
{
    if (R->left < Dst->left) R->left = Dst->left;
    if (R->top < Dst->top) R->top = Dst->top;
    if (R->right > Dst->right) R->right = Dst->right;
    if (R->bottom > Dst->bottom) R->bottom = Dst->bottom;
    if (R->left < 0) R->left = 0;
    if (R->top < 0) R->top = 0;
    if (R->right > (LONG)To->Width) R->right = (LONG)To->Width;
    if (R->bottom > (LONG)To->Height) R->bottom = (LONG)To->Height;
    if (R->left >= R->right || R->top >= R->bottom || R->right + X <= 0 || R->bottom + Y <= 0 ||
        R->left + X >= From->Width || R->top + Y >= From->Height) return FALSE;
    if (R->left + X < 0) R->left = (LONG)-X;
    if (R->top + Y < 0) R->top = (LONG)-Y;
    if (R->right + X > From->Width) R->right = (LONG)(From->Width - X);
    if (R->bottom + Y > From->Height) R->bottom = (LONG)(From->Height - Y);
    return R->left < R->right && R->top < R->bottom;
}

_IRQL_requires_(PASSIVE_LEVEL)
BOOLEAN Ps4SdmaBlit(BC250_DEVICE* Device, const PS4_BLIT_SURFACE* Source, const PS4_BLIT_SURFACE* Target,
                    const PS4_BLIT_SURFACE* Mirror, const RECT* Src, const RECT* Dst,
                    const RECT* Damage, ULONG Count, ULONG* Rows)
{
    LVP_HW* hw = Hw(Device);
    ULONGLONG src, dst, mirror = 0, cost = 0;
    ULONG packet[PS4_BLIT_WINDOWS * PS4_BLIT_WORDS + 16u], n = 0, lines = 0, waited = 0, i;
    const LONGLONG dx = (LONGLONG)Src->left - Dst->left, dy = (LONGLONG)Src->top - Dst->top;
    const ULONG per = Mirror ? 2u : 1u;
    if (!hw || !hw->Mmio || !hw->SdmaRunning || !hw->PagingStarted || !Device->VramEnabled ||
        g_FrameCopyClosed || !g_LiverpoolSubWindowCopy || KeGetCurrentIrql() != PASSIVE_LEVEL ||
        !Count || !Damage || Src->right != Dst->right + dx || Src->bottom != Dst->bottom + dy ||
        !Ps4BlitMc(Device, Source, &src) || !Ps4BlitMc(Device, Target, &dst) || !Ps4Separate(Source, Target)) return FALSE;
    if (Mirror && (!Ps4BlitMc(Device, Mirror, &mirror) || !Ps4Separate(Source, Mirror) ||
        !Ps4Separate(Target, Mirror) || Mirror->Width < Target->Width || Mirror->Height < Target->Height)) return FALSE;
    for (i = 0; i < Count; ++i) {
        RECT r = Damage[i];
        ULONG width, height;
        ULONGLONG from, bytes;
        if (!Ps4ClipDamage(&r, Dst, Target, Source, dx, dy)) continue;
        width = (ULONG)(r.right - r.left);
        height = (ULONG)(r.bottom - r.top);
        bytes = (ULONGLONG)width * height * 4u * per;
        if (bytes > 16ull * LVP_FRAME_COPY_CHUNK) return FALSE;
        if (n && (n + PS4_BLIT_WORDS * per > PS4_BLIT_WINDOWS * PS4_BLIT_WORDS ||
                  cost + bytes > 16ull * LVP_FRAME_COPY_CHUNK)) {
            if (!Ps4SubmitWindows(hw, packet, n, &waited)) return FALSE;
            n = 0;
            cost = 0;
        }
        from = src + (ULONGLONG)(r.top + dy) * Source->Pitch + (r.left + dx) * 4u;
        n += LvpEmitSdmaCopyRect32(packet + n, from, Source->Pitch / 4u,
            dst + (ULONGLONG)r.top * Target->Pitch + r.left * 4u, Target->Pitch / 4u, width, height);
        if (Mirror) n += LvpEmitSdmaCopyRect32(packet + n, from, Source->Pitch / 4u,
            mirror + (ULONGLONG)r.top * Mirror->Pitch + r.left * 4u, Mirror->Pitch / 4u, width, height);
        cost += bytes;
        lines = lines > 0x7fffffffu - height ? 0x7fffffffu : lines + height;
    }
    if (n && !Ps4SubmitWindows(hw, packet, n, &waited)) return FALSE;
    *Rows = lines;
    return TRUE;
}
#endif
