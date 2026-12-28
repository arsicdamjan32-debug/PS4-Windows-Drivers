// SPDX-License-Identifier: MIT
#pragma once
// Internal only. CopyDwords travels with a single kernel-built Present on
// every retry. Zero always means GFX, including UMD and GDI submissions.
NTSTATUS Ps4SubmitIb(_Inout_ BC250_DEVICE* Device, ULONG Vmid, ULONGLONG RootPhysical, ULONGLONG GpuAddress,
                     ULONG SizeBytes, _In_opt_ const BC250_GFX_SUBMIT_IDENTITY* Identity, _Out_ ULONG* Seq,
                     _Out_opt_ ULONG* VmidUsed, ULONG CopyDwords);
NTSTATUS Ps4Node0Submit(_Inout_ BC250_DEVICE* Device, ULONGLONG RootPhysical, ULONGLONG Va, ULONG Bytes,
                        _Out_ ULONG* Seq, ULONG CopyDwords);
BOOLEAN Ps4FrameCopyUnsafe(void);
BOOLEAN Ps4SdmaRecoveryNeeded(_In_ BC250_DEVICE* Device);

// Bc250GfxPresentSubmitMatches already checked the record size and exact IB
// binding. SDMA IB addresses and lengths must be aligned to eight dwords.
static inline BOOLEAN Ps4PresentWords(ULONG Version, ULONGLONG Va, ULONG Bytes, _Out_ ULONG* Words)
{
    *Words = 0;
    if (Version == 1) return TRUE;
    if ((Version & 255u) != 2u || !Va || (Va & 31u) || (Bytes & 31u) ||
        (Version >> 8) < 8 || ((Version >> 8) & 7u) || (Version >> 8) > Bytes / 4u) return FALSE;
    *Words = Version >> 8;
    return TRUE;
}
