"""Complete SDMA1 from the existing trap, drain the copy worker before stop."""


def apply(name,code,replace):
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
static FAST_MUTEX g_FrameCopyMutex;''')
        code=replace(code,'    ExInitializeFastMutex(&g_FrameCopyMutex);','''    Ps4FrameReset();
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
'''+code[end:]
        # Adapter recovery excludes new application submissions. The presentation
        # worker and the interrupt DPC have their own independent lifetimes.
        code=replace(code,'BOOLEAN LiverpoolSdmaRecover(_Inout_ BC250_DEVICE* Device)', '''static void Ps4CancelDeferredCopies(LVP_HW* hw)
{
    KIRQL irql;
    if (!hw->CopyOnSdma) return;
    KeAcquireSpinLock(&hw->CopyLock, &irql);
    // Do not send a deferred IB after reset advanced the predecessor fence.
    hw->CopyCount = hw->CopyHead = 0;
    hw->CopyIbVa = hw->CopyIbRoot = 0;
    hw->CopyIbDwords = 0;
    KeReleaseSpinLock(&hw->CopyLock, irql);
}

BOOLEAN LiverpoolSdmaRecover(_Inout_ BC250_DEVICE* Device)''')
        code=replace(code,'''    before = LvpRead(hw, LVP_mmSDMA0_STATUS_REG);
    LvpRingReset(&hw->Sdma[0]);''','''    // Join a frame copy already in progress and close admission before
    // touching either ring. Resume/reset itself still runs at PASSIVE_LEVEL.
    ExAcquireFastMutex(&g_FrameCopyMutex);
    const LONG wasClosed = InterlockedExchange(&g_FrameCopyClosed, 1);
    ExReleaseFastMutex(&g_FrameCopyMutex);
    Ps4CancelDeferredCopies(hw);
    before = LvpRead(hw, LVP_mmSDMA0_STATUS_REG);
    LvpRingReset(&hw->Sdma[0]);''')
        code=replace(code,'''    if (NT_SUCCESS(status))
        LvpWrite(hw, LVP_mmSDMA0_CNTL, LvpRead(hw, LVP_mmSDMA0_CNTL) | LVP_SDMA_CNTL_TRAP_ENABLE);''', '''    if (NT_SUCCESS(status) && hw->SdmaRunning) {
        LvpWrite(hw, LVP_mmSDMA0_CNTL, LvpRead(hw, LVP_mmSDMA0_CNTL) | LVP_SDMA_CNTL_TRAP_ENABLE);
        // Restore the same SDMA1 trap enabled at startup by LvpCopyPathTest.
        if (hw->CopyOnSdma)
            LvpWrite(hw, LVP_mmSDMA0_CNTL + LVP_SDMA1_REGISTER_OFFSET,
                     LvpRead(hw, LVP_mmSDMA0_CNTL + LVP_SDMA1_REGISTER_OFFSET) | LVP_SDMA_CNTL_TRAP_ENABLE);
        if (!wasClosed) InterlockedExchange(&g_FrameCopyClosed, 0);
    }''')
        code=replace(code,'    if (before == hw->Node0Seq) return TRUE;', '''    if (before == hw->Node0Seq) return TRUE;
    Ps4CancelDeferredCopies(hw);''')
        return code
    if name!='wddm.c': return code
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
