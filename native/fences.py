"""Complete SDMA1 from the existing trap, drain the copy worker before stop."""


def _route(name,code,replace):
    if name not in ('wddm.c','gfx.c','liverpool_wddm.c'): return code
    code=replace(code,'#include "bc250kmd.h"','#include "bc250kmd.h"\n#include "ps4_sdma.h"')
    if name=='wddm.c':
        code=replace(code,'                                  ULONGLONG GpuVa, ULONG Bytes, UINT FenceId, UINT Node, ULONGLONG HipId)',
                     '                                  ULONGLONG GpuVa, ULONG Bytes, UINT FenceId, UINT Node, ULONGLONG HipId, ULONG CopyDwords)')
        code=replace(code,'    status = GfxSubmitIb(Device, BC250_VMID_AUTO, Context->RootPhysical, GpuVa, Bytes, &identity, &seq, &vmid);',
                     '    status = Ps4SubmitIb(Device, BC250_VMID_AUTO, Context->RootPhysical, GpuVa, Bytes, &identity, &seq, &vmid, CopyDwords);')
        code=replace(code,'    _In_z_ const char* What)\n{\n    BC250_WDDM_HOLD hold;',
                     '    _In_z_ const char* What, ULONG CopyDwords)\n{\n    BC250_WDDM_HOLD hold;')
        retry='WddmSubmitHardware(Device, Wddm, Context, GpuVa, Bytes, FenceId, Node, 0)'
        if code.count(retry)!=2: raise ValueError('Unexpected held hardware submit sites')
        code=code.replace(retry,retry[:-1]+', CopyDwords)')
        code=replace(code,'return WddmSubmitHardware(Device, Wddm, Context, GpuVa, Bytes, FenceId, Node, HipId);',
                     'return WddmSubmitHardware(Device, Wddm, Context, GpuVa, Bytes, FenceId, Node, HipId, 0);')
        code=replace(code,'pSubmitCommand->SubmissionFenceId, node, "kernel"))',
                     'pSubmitCommand->SubmissionFenceId, node, "kernel", 0))')
        code=replace(code,'if (Context->Device->Liverpool && LiverpoolPresentOnSdma(Context->Device)) {',
                     'if (Context->Device->Liverpool && !(ib & 31u) && LiverpoolPresentOnSdma(Context->Device)) {')
        start=code.index('        // ps4: a record of version 2 holds SDMA packets:')
        end=code.index('        if (WddmSubmitHeldHardware(',start)
        code=code[:start]+'''        // Keep the validated route on this submission's stack. A busy retry
        // can interleave with a different packet using the same VA and root.
        ULONG copyDwords;
        if (!Ps4PresentWords(((const ULONG*)pSubmitCommand->pDmaBufferPrivateData)[1],
                              pSubmitCommand->DmaBufferVirtualAddress, pSubmitCommand->DmaBufferSize, &copyDwords) ||
            (copyDwords && !device->Liverpool)) {
            InterlockedIncrement64(&wddm->GpuPresentSubmitRejected);
            return STATUS_INVALID_PARAMETER;
        }
'''+code[end:]
        return replace(code,'pSubmitCommand->SubmissionFenceId,node,"present"))',
                       'pSubmitCommand->SubmissionFenceId,node,"present",copyDwords))')
    # Keep the existing entry points for callers submitting plain GFX IBs.
    if name=='gfx.c':
        start=code.index('NTSTATUS GfxSubmitIb(')
        end=code.index('\n{',start)
        header=code[start:end].replace('GfxSubmitIb(','Ps4SubmitIb(')[:-1]+', ULONG CopyDwords)'
        code=code[:end]+'''
{
    return Ps4SubmitIb(Device, Vmid, RootPhysical, GpuAddress, SizeBytes, Identity, Seq, VmidUsed, 0);
}

'''+header+code[end:]
        code=replace(code,'        else status = LiverpoolNode0Submit(Device, RootPhysical, GpuAddress, SizeBytes, Seq);',
                     '''        else if (CopyDwords && (Identity->ContextFlags & BC250_PJ_CTX_UMD)) status = STATUS_ACCESS_DENIED;
        else status = Ps4Node0Submit(Device, RootPhysical, GpuAddress, SizeBytes, Seq, CopyDwords);''')
        return replace(code,'    ProgressEnter(ProgressSiteGfxSubmit);   // before GartLock:',
                       '    if (CopyDwords) return STATUS_INVALID_PARAMETER;\n    ProgressEnter(ProgressSiteGfxSubmit);   // before GartLock:')
    # Both engines must reject an IB that crosses the advertised GPU VA limit.
    # Check the starting address first so the remaining-range subtraction is safe.
    code=replace(code,'''        (RootPhysical & 0xFFFull) != 0 || (Va >> LVP_VM_VA_BITS) != 0)
        return STATUS_INVALID_PARAMETER;''','''        (RootPhysical & 0xFFFull) != 0 || Va == 0 || (Va >> LVP_VM_VA_BITS) != 0 ||
        Bytes > (1ull << LVP_VM_VA_BITS) - Va)
        return STATUS_INVALID_PARAMETER;''')
    start=code.index('void LiverpoolMarkCopyIb(')
    end=code.index('static NTSTATUS Node0SubmitCopy(',start)
    code=code[:start]+code[end:]
    code=replace(code,'    hw->CopyIbVa = hw->CopyIbRoot = 0;\n    hw->CopyIbDwords = 0;\n','')
    start=code.index('NTSTATUS LiverpoolNode0Submit(')
    end=code.index('\n{',start)
    header=code[start:end].replace('LiverpoolNode0Submit(','Ps4Node0Submit(')[:-1]+', ULONG CopyDwords)'
    code=code[:end]+'''
{
    return Ps4Node0Submit(Device, RootPhysical, Va, Bytes, Seq, 0);
}

'''+header+code[end:]
    start=code.index('    if (hw->CopyOnSdma && hw->CopyIbVa == Va')
    end=code.index('    done = ',start)
    return code[:start]+'''    // Do not admit a new GFX job while an unretired frame still owns
    // surfaces. Once reset resolves it, only the SDMA path stays closed.
    if (Ps4FrameCopyUnsafe()) return STATUS_DEVICE_NOT_READY;
    if (CopyDwords) {
        // A stale/malformed SDMA record must never run on the command processor
        // or use an address silently rounded down by the IB packet emitter.
        if (!hw->CopyOnSdma || !hw->SdmaRunning || g_FrameCopyClosed) return STATUS_DEVICE_NOT_READY;
        if ((Va & 31u) || (Bytes & 31u) || (CopyDwords & 7u) || CopyDwords > Bytes / 4u)
            return STATUS_INVALID_PARAMETER;
        return Node0SubmitCopy(hw, RootPhysical, Va, CopyDwords * 4u, Seq);
    }
'''+code[end:]


def _synchronize(name,code,replace):
    if name=='liverpool_paging.c':
        # These engines share the exact same three buffers. A timeout leaves
        # ownership with the first engine until the existing stop below.
        code=replace(code,'    NTSTATUS status, result = STATUS_SUCCESS;', '    NTSTATUS status;')
        code=replace(code,'''            if (!NT_SUCCESS(status)) result = status;
            else GuardLog("liverpool: paging: sdma%lu PASS''','''            // The preceding IB can still own all three pages on a timeout.
            if (!NT_SUCCESS(status)) break;
            GuardLog("liverpool: paging: sdma%lu PASS''')
        return replace(code,'        status = result;\n','')
    if name=='liverpool_sdma.c':
        code=replace(code,'    if (!SdmaSoftReset(Hw)) GuardLog("liverpool: sdma: note, SRBM_SOFT_RESET holds the display bit; no SDMA reset");',
                       '''    if (!SdmaSoftReset(Hw)) {
        GuardLog("liverpool: sdma: SRBM_SOFT_RESET holds the display bit, refusing to reuse the rings");
        return STATUS_DEVICE_HARDWARE_ERROR;
    }''')
        # The same two existing write-back tests must pass on a restart. A
        # successful MMIO programming sequence alone is not a retirement.
        code=replace(code,'''    status = LvpSdmaResume(Hw);
    if (!NT_SUCCESS(status)) return status;
    return SdmaRingTests(Hw);''','''    return LvpSdmaResume(Hw);''')
        code=replace(code,'''    Hw->SdmaRunning = TRUE;
    return STATUS_SUCCESS;''','''    const NTSTATUS tested = SdmaRingTests(Hw);
    if (!NT_SUCCESS(tested)) {
        SdmaHalt(Hw);
        return tested;
    }
    Hw->SdmaRunning = TRUE;
    return STATUS_SUCCESS;''')
        return replace(code,'            status = STATUS_IO_TIMEOUT;','            status = STATUS_IO_TIMEOUT;\n            break;')
    if name=='gfx.c':
        start=code.index('    if (GfxAccessAcquire(Device) == NULL)',code.index('BOOLEAN GfxLiverpoolPagingRecover('))
        end=code.index('    GfxAccessRelease(Device);',start)
        return code[:start]+'''    // Both engines share a reset. A lost SDMA1 frame or node-0 copy
    // requires it even when the paging fence on SDMA0 is already current.
    gfx = GfxAccessAcquire(Device);
    if (gfx == NULL) return FALSE;
    if (gfx->Liverpool == NULL || gfx->PagingDevicePtr == NULL) {
        GfxAccessRelease(Device);
        return FALSE;
    }
    const BOOLEAN paging = InterlockedCompareExchange(&gfx->PagingSubmitInFlight, 0, 0) != 0 &&
        !bc250_fence_reached((ULONG)bc250_sdma_fence_read(gfx->PagingDevicePtr, BC250_PAGING_FENCE_SLOT),
                             gfx->PagingSubmitSeq);
    if (paging || Ps4SdmaRecoveryNeeded(Device)) {
        ok = LiverpoolSdmaRecover(Device);
        if (ok && paging) {
            *(volatile u32*)((char*)gfx->PagingDevicePtr->sdma.fence_mem.cpu + BC250_PAGING_FENCE_SLOT * 8u) =
                gfx->PagingSubmitSeq;
            KeMemoryBarrier();
        }
        GuardLog("gfx: Liverpool SDMA reset %s (paging outstanding %u)", ok ? "done" : "FAILED", (UINT)paging);
    }
'''+code[end:]
    if name=='liverpool_hw.c':
        code=replace(code,'void LiverpoolDpc(_In_ BC250_DEVICE* Device)', '''extern void Ps4FrameSignal(void);
void LiverpoolDpc(_In_ BC250_DEVICE* Device)''')
        return replace(code,'    LvpIhDrain(hw);','''    const LONG traps = hw->IhSdmaTrap;
    LvpIhDrain(hw);
    if (Device->FullWddm && hw->IhSdmaTrap != traps) Ps4FrameSignal();''')
    if name=='liverpool_wddm.c':
        code=replace(code,'#define LVP_FRAME_COPY_POLL_US  200000u\n','')
        code=replace(code,'static FAST_MUTEX g_FrameCopyMutex;', '''#define LVP_FRAME_COPY_POLL_US  200000u
#include "ps4_fence.h"
static FAST_MUTEX g_FrameCopyMutex;
static volatile LONG g_FrameCopyUnresolved;

// A timeout quarantines SDMA1 until the next start. CPU access must wait
// until a successful adapter reset also proves the old DMA cannot resume.
BOOLEAN Ps4FrameCopyUnsafe(void)
{
    return g_FrameCopyUnresolved != 0;
}''')
        code=replace(code,'    ExInitializeFastMutex(&g_FrameCopyMutex);','''    Ps4FrameReset();
    InterlockedExchange(&g_FrameCopyUnresolved, 0);
    ExInitializeFastMutex(&g_FrameCopyMutex);''')
        start=code.index('// The first part of the wait spins')
        end=code.index('// One SDMA1 submission',start)
        code=code[:start]+code[end:]
        code=replace(code,'    LARGE_INTEGER tick;\n\n    *Waited = 0;','    BOOLEAN done;\n\n    *Waited = 0;')
        start=code.index('    {\n        const ULONGLONG submitted = KeQueryInterruptTime();',code.index('static BOOLEAN LvpFrameCopyBatch('))
        end=code.index('        InterlockedExchange(&g_FrameCopyClosed, 1);',start)
        code=code[:start]+'''    done = Ps4WaitForFrame(&hw->WbData[LVP_WB_SDMA1_FENCE], seq, hw->CopyOnSdma, &waited);
    *Waited = waited;
    if (done) {
        InterlockedIncrement(&g_FrameCopyWinCount);
        InterlockedAdd64(&g_FrameCopyWinTotalUs, waited);
        if ((LONG)waited > g_FrameCopyWinMaxUs) InterlockedExchange(&g_FrameCopyWinMaxUs, (LONG)waited);
    } else {
        InterlockedExchange(&g_FrameCopyUnresolved, 1);
'''+code[end:]
        code=replace(code,'// the callers fall back to the CPU, nothing is submitted to SDMA1 again.',
                     '// defer CPU access until adapter reset, and keep SDMA1 closed for this start.')
        code=replace(code,'    while (hw->CopyCount != 0) {','    while (!g_FrameCopyClosed && hw->CopyCount != 0) {')
        code=replace(code,'    return hw != NULL && hw->Node0Ready && hw->CopyOnSdma && hw->SdmaRunning;',
                     '    return hw != NULL && hw->Node0Ready && hw->CopyOnSdma && hw->SdmaRunning && !g_FrameCopyClosed;')
        code=replace(code,'    if (hw->CopyCount != 0 || (LONG)(((volatile ULONG*)hw->Node0Fence.Va)[0] - hw->Node0Seq) < 0) {',
                     '''    if (g_FrameCopyClosed) {
        KeReleaseSpinLock(&hw->CopyLock, irql);
        return STATUS_DEVICE_NOT_READY;
    }
    if (hw->CopyCount != 0 || (LONG)(((volatile ULONG*)hw->Node0Fence.Va)[0] - hw->Node0Seq) < 0) {''')
        # Adapter recovery excludes new application submissions. The presentation
        # worker and the interrupt DPC have their own independent lifetimes.
        code=replace(code,'BOOLEAN LiverpoolSdmaRecover(_Inout_ BC250_DEVICE* Device)', '''// With submissions drained and scanout locked, a copy may still be
// outstanding behind an older GFX job, even if the newest job is GFX too.
BOOLEAN Ps4SdmaRecoveryNeeded(_In_ BC250_DEVICE* Device)
{
    LVP_HW* hw = Hw(Device);
    if (!hw || !hw->PagingStarted || !hw->SdmaRunning || Ps4FrameCopyUnsafe()) return TRUE;
    if (hw->Node0Ready && hw->CopyOnSdma) {
        if (!hw->Node0Fence.Va) return TRUE;
        const ULONG done = ((volatile ULONG*)hw->Node0Fence.Va)[0];
        if (done != hw->Node0Seq) {
            for (ULONG i = 0; i < RTL_NUMBER_OF(hw->CopyVmidSeq); i++) {
                if (hw->CopyVmidRoot[i] && (LONG)(done - hw->CopyVmidSeq[i]) < 0) return TRUE;
            }
        }
    }
    return FALSE;
}

static void Ps4CancelDeferredCopies(LVP_HW* hw)
{
    KIRQL irql;
    if (!hw->CopyOnSdma) return;
    KeAcquireSpinLock(&hw->CopyLock, &irql);
    // Do not send a deferred IB after reset advanced the predecessor fence.
    hw->CopyCount = hw->CopyHead = 0;
    KeReleaseSpinLock(&hw->CopyLock, irql);
}

BOOLEAN LiverpoolSdmaRecover(_Inout_ BC250_DEVICE* Device)''')
        code=replace(code,'''    before = LvpRead(hw, LVP_mmSDMA0_STATUS_REG);
    LvpRingReset(&hw->Sdma[0]);
    LvpRingReset(&hw->Sdma[1]);''','''    // Join a frame copy already in progress and close admission before
    // touching either ring. Resume/reset itself still runs at PASSIVE_LEVEL.
    ExAcquireFastMutex(&g_FrameCopyMutex);
    const LONG wasClosed = InterlockedExchange(&g_FrameCopyClosed, 1);
    ExReleaseFastMutex(&g_FrameCopyMutex);
    Ps4CancelDeferredCopies(hw);
    // LvpSdmaResume resets the ring storage only after halting the engines.
    before = LvpRead(hw, LVP_mmSDMA0_STATUS_REG);''')
        code=replace(code,'''    if (NT_SUCCESS(status))
        LvpWrite(hw, LVP_mmSDMA0_CNTL, LvpRead(hw, LVP_mmSDMA0_CNTL) | LVP_SDMA_CNTL_TRAP_ENABLE);''', '''    if (NT_SUCCESS(status) && hw->SdmaRunning) {
        LvpWrite(hw, LVP_mmSDMA0_CNTL, LvpRead(hw, LVP_mmSDMA0_CNTL) | LVP_SDMA_CNTL_TRAP_ENABLE);
        // Restore the same SDMA1 trap enabled at startup by LvpCopyPathTest.
        if (hw->CopyOnSdma)
            LvpWrite(hw, LVP_mmSDMA0_CNTL + LVP_SDMA1_REGISTER_OFFSET,
                     LvpRead(hw, LVP_mmSDMA0_CNTL + LVP_SDMA1_REGISTER_OFFSET) | LVP_SDMA_CNTL_TRAP_ENABLE);
        InterlockedExchange(&g_FrameCopyUnresolved, 0);
        if (!wasClosed) InterlockedExchange(&g_FrameCopyClosed, 0);
    }''')
        code=replace(code,'    before = ((volatile ULONG*)hw->Node0Fence.Va)[0];', '''    if (!hw->Node0Fence.Va || !hw->Mmio) return FALSE;
    before = ((volatile ULONG*)hw->Node0Fence.Va)[0];''')
        code=replace(code,'    if (before == hw->Node0Seq) return TRUE;', '''    if (before == hw->Node0Seq) return TRUE;
    Ps4CancelDeferredCopies(hw);''')
        return replace(code,'    InterlockedIncrement(&hw->Node0Resets);', '''    InterlockedIncrement(&hw->Node0Resets);
    // A failed restart does not release any allocations owned by this job.
    if (!NT_SUCCESS(status)) return FALSE;''')
    if name!='wddm.c': return code
    code=replace(code,'''        (void)GfxLiverpoolPagingRecover(Device);
        // and a node 0 job that did not end by a GFX restart; its in-flight mark then goes (GfxReopenAfterAbort).
        if (LiverpoolNode0Recover(Device)) (void)GfxReopenAfterAbort(Device);''','''        // The independent flip worker also submits SDMA1. Exclude its next
        // copy until we have inspected the fences and completed recovery.
        DcnScanoutLock(Device);
        if (!GfxLiverpoolPagingRecover(Device)) busy = BC250_ADAPTER_BUSY_PAGING_RING;
        else if (!LiverpoolNode0Recover(Device) || !GfxReopenAfterAbort(Device)) busy = BC250_ADAPTER_BUSY_GFX_RING;
        DcnScanoutUnlock(Device);
        if (busy) goto refuse;''')
    code=replace(code,'    if (wddm != NULL && Bc250SoftRecoveryWanted(wddm->HangRecoveryMode, pResetEngine->NodeOrdinal))',
                 '''    // A node-only reset cannot stop SDMA1 on a lost frame fence.
    if (device->Liverpool && pResetEngine->NodeOrdinal == BC250_WDDM_NODE_3D && Ps4FrameCopyUnsafe()) goto refuseReset;
    if (wddm != NULL && Bc250SoftRecoveryWanted(wddm->HangRecoveryMode, pResetEngine->NodeOrdinal))''')
    code=replace(code,'static void WddmLiverpoolFlipCopyDrain(void);', '''static void WddmLiverpoolFlipCopyStart(void);
static void WddmLiverpoolFlipCopyDrain(void);''')
    code=replace(code,'    InterlockedExchangePointer(&Device->Wddm,wddm);','''    if (Device->Liverpool) WddmLiverpoolFlipCopyStart();
    InterlockedExchangePointer(&Device->Wddm,wddm);''')
    code=replace(code,'static VOID WddmLiverpoolFlipCopyWork(_In_ PVOID Parameter)', '''static EX_RUNDOWN_REF g_LvpFlipReferences;
static void WddmLiverpoolFlipCopyStart(void)
{
    ExInitializeRundownProtection(&g_LvpFlipReferences);
    InterlockedExchange64(&g_LvpFlipCopyLast, 0);
    InterlockedExchange64(&g_LvpFlipCopyStamp, 0);
    g_LvpFlipCopies = g_LvpFlipCopySkips = g_LvpFlipCopyMaxMs = g_LvpFlipCopyLogged = g_LvpFlipQueueMaxMs = 0;
}

static VOID WddmLiverpoolFlipCopyWork(_In_ PVOID Parameter)''')
    code=replace(code,'    InterlockedExchange(&g_LvpFlipCopyBusy, 0);\n}', '''    InterlockedExchange(&g_LvpFlipCopyBusy, 0);
    ExReleaseRundownProtection(&g_LvpFlipReferences);
}''')
    code=replace(code,'    InterlockedExchange64(&g_LvpFlipCopyStamp, (LONG64)now);','''    if (!ExAcquireRundownProtection(&g_LvpFlipReferences)) {
        InterlockedExchange(&g_LvpFlipCopyBusy, 0);
        return;
    }
    InterlockedExchange64(&g_LvpFlipCopyStamp, (LONG64)now);''')
    start=code.index('// PASSIVE_LEVEL, from WddmStop: no copy may run past the stop.')
    end=code.index('// From the interrupt DPC on the full table:',start)
    return code[:start]+'''// PASSIVE_LEVEL after the last VSync DPC was joined. A busy timeout must
// never release the framebuffer, device or WDDM state under a delayed worker.
static void WddmLiverpoolFlipCopyDrain(void)
{
    ExWaitForRundownProtectionRelease(&g_LvpFlipReferences);
    if (g_LvpFlipCopies != 0 || g_LvpFlipCopySkips != 0)
        GuardLog("liverpool: flip copy: %ld copies (longest %ld ms), %ld skipped", g_LvpFlipCopies,
                 g_LvpFlipCopyMaxMs, g_LvpFlipCopySkips);
}

'''+code[end:]


def apply(name,code,replace):
    code=_route(name,code,replace)
    code=_synchronize(name,code,replace)
    if name=='liverpool.c':
        # The passive flip worker and a present submission can overlap. Keep the
        # confirmation counter and the one-shot durable publication single-owner.
        code=replace(code,'void LiverpoolPresented(_Inout_ BC250_DEVICE* Device)', '''static volatile LONG g_Ps4PresentOwner;
static void Ps4ObservePresentation(_Inout_ BC250_DEVICE* Device)''')
        return replace(code,'// ---- the device life cycle', '''void LiverpoolPresented(_Inout_ BC250_DEVICE* Device)
{
    if (KeGetCurrentIrql() != PASSIVE_LEVEL) return;
    if (InterlockedCompareExchange(&g_Ps4PresentOwner, 1, 0) != 0) return;
    Ps4ObservePresentation(Device);
    InterlockedExchange(&g_Ps4PresentOwner, 0);
}

// ---- the device life cycle''')
    if name=='liverpool_wddm.c':
        code=replace(code,'NTSTATUS LiverpoolGpuStartup(','''static void Ps4ResetFlipCache(void);
NTSTATUS LiverpoolGpuStartup(''')
        code=replace(code,'    Ps4FrameReset();','    Ps4ResetFlipCache();\n    Ps4FrameReset();')
        code=replace(code,'static ULONG g_LvpFlipFirmwareSwap;', '''static ULONG g_LvpFlipFirmwareSwap;
static volatile LONG g_Ps4FlipAsked;

// PnP restart can reuse the image and inherit a different GOP surface. The
// previous flip worker has drained and WddmStart has not published the new one.
static void Ps4ResetFlipCache(void)
{
    g_LvpScanCard = 0;
    g_LvpFlipFirmwareSaved = g_LvpFlipRefused = g_LvpFlipStuck = g_LvpFlipCount = g_Ps4FlipAsked = 0;
    g_LvpFlipHighWritten = g_LvpFlipSwap = -1;
    g_LvpFlipFirmwareLow = g_LvpFlipFirmwareHigh = g_LvpFlipFirmwareSwap = 0;
}''')
        code=replace(code,'    if (InterlockedCompareExchange(&g_LvpFlipFirmwareSaved, 1, 0) == 0) {','''    // This can run at DIRQL. A competing caller must never spin or observe
    // partially populated firmware state, even on the bugcheck restore path.
    const LONG cached = InterlockedCompareExchange(&g_LvpFlipFirmwareSaved, -1, 0);
    if (cached < 0) return FALSE;
    if (cached == 0) {''')
        code=replace(code,'|| g_LvpFlipFirmwareLow == 0xFFFFFFFFu) {', '''|| g_LvpFlipFirmwareLow == 0xFFFFFFFFu ||
            g_LvpFlipFirmwareHigh == 0xFFFFFFFFu || g_LvpFlipFirmwareSwap == 0xFFFFFFFFu) {''')
        code=replace(code,'    }\n    if (g_LvpFlipRefused) return FALSE;', '''        InterlockedExchange(&g_LvpFlipFirmwareSaved, 1);
    }
    if (g_LvpFlipRefused) return FALSE;''')
        code=replace(code,'|| !g_LvpFlipFirmwareSaved ||', '|| InterlockedCompareExchange(&g_LvpFlipFirmwareSaved, 1, 1) != 1 ||')
        code=replace(code,'    static volatile LONG asked;\n','')
        code=code.replace('&asked, 0','&g_Ps4FlipAsked, 0').replace('InterlockedIncrement(&asked)', 'InterlockedIncrement(&g_Ps4FlipAsked)')
        code=replace(code,'        LvpFlipWrite(hw, (ULONG)(CardMc >> 32), (ULONG)CardMc);', '''        InterlockedExchange(&g_Ps4FlipAsked, 0);
        LvpFlipWrite(hw, (ULONG)(CardMc >> 32), (ULONG)CardMc);''')
    if name=='wddm.c':
        start=code.index('// PS4 (Liverpool): flip by copy.')
        end=code.index('#define LVP_FLIP_COPY_REFRESH_MS',start)
        code=code[:start]+'''// Prefer a verified direct page flip. Otherwise keep scanning the GOP and
// submit an exact visible rectangle on SDMA1. No CPU mapping of the primary.
#include "ps4_scanout.h"
'''+code[end:]
        code=replace(code,'    ExInitializeRundownProtection(&g_LvpFlipReferences);','''    g_LvpFlipCopyBusy = g_LvpTickBusy = g_LvpVBlankTicks = g_LvpTimerTicks = 0;
    g_LvpVBlankLast = 0;
    ExInitializeRundownProtection(&g_LvpFlipReferences);''')
        code=replace(code,'''    ULONG pitch, rows, y;
    SIZE_T bytes;
    BOOLEAN swap;
    const UCHAR* map;
    PHYSICAL_ADDRESS at;''','''    ULONG pitch, path;
    BOOLEAN swap;
    const ULONGLONG base = (ULONGLONG)device->VramPhysical.QuadPart;
    const ULONGLONG dest = (ULONGLONG)post->PhysicAddress.QuadPart;''')
        code=replace(code,'    // The CRTC scans this surface out itself (page flip):', '''    if (Ps4FrameCopyUnsafe()) goto out;
    // The CRTC scans this surface out itself (page flip):''')
        start=code.index('    // The firmware framebuffer itself (the POST primary):')
        end=code.index('    {\n        const LONG ms =',start)
        code=code[:start]+'''    path = Ps4ScanoutPath(base, device->VramLength, physical, dest, framebufferLength,
                          post->Width, post->Height, pitch, post->Pitch, swap);
    if (path == Ps4ScanDirect && LiverpoolFlipScanned() == 0) {
        // The active primary IS the POST surface. This is a presentation,
        // even though no bytes need moving. Preserve the desktop guard.
        LiverpoolPresented(device);
        goto out;
    }
    // Serialize with both the CPU fallback and recovery. A worker waiting
    // for a previous blit must validate the current primary after acquiring.
    DcnScanoutLock(device);
    const BOOLEAN copied = !WddmStopping(wddm) && path == Ps4ScanCopy && !Ps4FrameCopyUnsafe() &&
        post == (device->RuntimePostValid ? &device->RuntimePost : &device->Post) &&
        dest == (ULONGLONG)post->PhysicAddress.QuadPart &&
        framebuffer == (device->RuntimePostValid ? device->RuntimeFramebuffer : device->Framebuffer) &&
        framebufferLength == (device->RuntimePostValid ? device->RuntimeFramebufferLength : device->FramebufferLength) &&
        Ps4ScanoutPath(base, device->VramLength, physical, dest, framebufferLength,
                       post->Width, post->Height, pitch, post->Pitch, swap) == Ps4ScanCopy &&
        dest - base <= ~(ULONGLONG)0 - device->VramMcBase && LiverpoolFlipScanned() == 0 &&
        card == InterlockedCompareExchange64(&wddm->PrimaryAddress.QuadPart, 0, 0) &&
        sequence == InterlockedCompareExchange(&wddm->PrimarySequence, 0, 0) &&
        LiverpoolRectCopy(device, (ULONGLONG)card, pitch, device->VramMcBase + (dest - base), post->Pitch,
                          post->Width * 4u, post->Height);
    if (!copied && Ps4FrameCopyUnsafe()) WddmReportEngineFault(device, "SDMA1 frame fence", FALSE);
    DcnScanoutUnlock(device);
    if (!copied) {
        InterlockedIncrement(&g_LvpFlipCopySkips);
        goto out;
    }
'''+code[end:]
        code=replace(code,'physical, pitch, wddm->PrimaryPlaneFormat, y, ms);', 'physical, pitch, wddm->PrimaryPlaneFormat, post->Height, ms);')
    return code
