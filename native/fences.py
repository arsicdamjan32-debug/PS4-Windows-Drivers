"""Complete SDMA1 from the existing trap, drain the copy worker before stop."""


def _synchronize(name,code,replace):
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


def apply(name,code,replace):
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
    if (path != Ps4ScanCopy || dest - base > ~(ULONGLONG)0 - device->VramMcBase ||
        LiverpoolFlipScanned() != 0 || card != InterlockedCompareExchange64(&wddm->PrimaryAddress.QuadPart, 0, 0) ||
        !LiverpoolRectCopy(device, (ULONGLONG)card, pitch, device->VramMcBase + (dest - base), post->Pitch,
                           post->Width * 4u, post->Height)) {
        InterlockedIncrement(&g_LvpFlipCopySkips);
        goto out;
    }
'''+code[end:]
        code=replace(code,'physical, pitch, wddm->PrimaryPlaneFormat, y, ms);', 'physical, pitch, wddm->PrimaryPlaneFormat, post->Height, ms);')
    return code
