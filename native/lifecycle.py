"""Guard the Liverpool interrupt, software blanking and startup confirmation paths."""


def interrupts(code, replace):
    code = replace(code, 'void LvpIhReport(', '''// Single adapter, reset after the DPC rundown in LvpIhStop.
static volatile LONG g_Ps4IhInvalid;
void LvpIhReport(''')
    code = replace(code, '    Hw->IhWptr = NULL;', '''    const LONG invalid = InterlockedExchange(&g_Ps4IhInvalid, 0);
    if (invalid) GuardLog("liverpool: rejected %ld invalid IH cursor snapshots", invalid);
    Hw->IhWptr = NULL;''')
    code = replace(code, '    ULONG wptr, pass;', '    ULONG wptr, pass, priorRaw = 0;')
    code = replace(code, '    const volatile ULONG* ring = (const volatile ULONG*)Hw->Ih.Va;',
                   '    const volatile ULONG* ring;')
    code = replace(code, '        wptr = LvpIhWptr(*Hw->IhWptr, LVP_IH_RING_BYTES, &Hw->IhRptr, &overflow);', '''        ULONG raw, remaining;
        ring = (const volatile ULONG*)Hw->Ih.Va;
        if (!Hw->IhWptr) break;
        raw = *Hw->IhWptr;
        // A posted clear may not have reached the writeback page by pass two.
        // Do not replay the same ring or double-count its completion vectors.
        if (pass && raw == priorRaw && (raw & LVP_IH_RB_WPTR_OVERFLOW)) break;
        priorRaw = raw;
        // CIK stores byte cursors with one overflow flag (liverpool_pure.h).
        // A four-DWORD step cannot reach an unaligned producer. Never consume,
        // acknowledge or reset a malformed cursor, including during overflow.
        if ((raw & ~LVP_IH_RB_WPTR_OVERFLOW) >= LVP_IH_RING_BYTES ||
            Hw->IhRptr >= LVP_IH_RING_BYTES ||
            ((Hw->IhRptr | (raw & ~LVP_IH_RB_WPTR_OVERFLOW)) & 15u)) {
            InterlockedIncrement(&g_Ps4IhInvalid);
            break;
        }
        wptr = LvpIhWptr(raw, LVP_IH_RING_BYTES, &Hw->IhRptr, &overflow);
        remaining = ((wptr - Hw->IhRptr) & mask) >> 4;''')
    return replace(code, '        while (Hw->IhRptr != wptr) {',
                   '        for (; remaining; --remaining) {')


def timers(code, replace):
    code = replace(code, 'static void WddmVSyncDpcRoutine(', '''static BOOLEAN Ps4TryTimerTick(const BC250_DEVICE* device)
{
    BC250_WDDM* wddm;
    LONG64 last;
    // Acquire before sampling the hardware timestamp. A V_UPDATE that
    // finished between a stale sample and acquisition wins this tick.
    if (InterlockedCompareExchange(&g_LvpTickBusy, 1, 0) != 0) return FALSE;
    wddm = (BC250_WDDM*)device->Wddm;
    last = InterlockedCompareExchange64(&g_LvpVBlankLast, 0, 0);
    if (!wddm || !wddm->VSyncArmed || WddmStopping(wddm) || Ps4Power != PowerDeviceD0 ||
        (last && (LONG64)KeQueryInterruptTime() - last < LVP_VBLANK_STALE_100NS)) {
        InterlockedExchange(&g_LvpTickBusy, 0);
        return FALSE;
    }
    return TRUE;
}

static void WddmVSyncDpcRoutine(''')
    code = replace(code, '''        const LONG64 last = InterlockedCompareExchange64(&g_LvpVBlankLast, 0, 0);
        if (last != 0 && (LONG64)KeQueryInterruptTime() - last < LVP_VBLANK_STALE_100NS) return;
        if (InterlockedCompareExchange(&g_LvpTickBusy, 1, 0) != 0) return;''',
                   '        if (!Ps4TryTimerTick(device)) return;')
    code = replace(code,
                   '    if (wddm == NULL || !Device->FullWddm || !wddm->VSyncArmed) return;     // as the timer: only while a source is visible',
                   '''    // A hidden D0 source still owes requested VSync. Reject other power
    // states before claiming tick ownership or entering the reporting path.
    if (wddm == NULL || !Device->FullWddm || !wddm->VSyncArmed || Ps4Power != PowerDeviceD0) return;''')
    code = replace(code, '    KTIMER VSyncTimer;', '''    PEX_TIMER Ps4VsyncTimer;          // Optional adapter-owned high-resolution fallback.
    KTIMER VSyncTimer;''')
    code = replace(code, '    InterlockedExchangePointer(&Device->Wddm,wddm);', '''    // All fallible initialization is complete. Allocate before publication.
    if (Device->Liverpool && !Device->VidPnFlipEnabled) {
        wddm->Ps4VsyncTimer = ExAllocateTimer(Ps4VsyncTick, Device, EX_TIMER_HIGH_RESOLUTION);
        if (!wddm->Ps4VsyncTimer) GuardLog("liverpool: standard software VSync timer in use");
    }
    InterlockedExchangePointer(&Device->Wddm,wddm);''')
    for spacing in [' ', '']:
        anchor = 'KeSetTimerEx(' + (','+spacing).join(['&wddm->VSyncTimer','due','BC250_WDDM_VSYNC_MS','&wddm->VSyncDpc']) + ');'
        code = replace(code, anchor, 'Ps4SetVsyncTimer(wddm, due);')
    assert code.count('KeCancelTimer(&wddm->VSyncTimer);') == 4
    code = code.replace('KeCancelTimer(&wddm->VSyncTimer);','Ps4CancelVsyncTimer(wddm);')
    code = replace(code, '    InterlockedExchangePointer(&Device->Wddm, NULL);', '''    // At PASSIVE_LEVEL, outside the spin lock. Stop admission first, then
    // join any active EX_TIMER callback before detaching its Device context.
    if (wddm->Ps4VsyncTimer) {
        ExDeleteTimer(wddm->Ps4VsyncTimer, TRUE, TRUE, NULL);
        wddm->Ps4VsyncTimer = NULL;
    }
    InterlockedExchangePointer(&Device->Wddm, NULL);''')
    code = replace(code, 'static void WddmVSyncArm(', '''static EXT_CALLBACK Ps4VsyncTick;
static VOID Ps4VsyncTick(_In_ PEX_TIMER Timer, _In_opt_ PVOID Context)
{
    BC250_DEVICE* device = (BC250_DEVICE*)Context;
    BC250_WDDM* wddm = (BC250_WDDM*)device->Wddm;
    if (wddm && wddm->Ps4VsyncTimer == Timer && wddm->VSyncArmed)
        WddmVSyncDpcRoutine(&wddm->VSyncDpc, Context, NULL, NULL);
}

static void Ps4SetVsyncTimer(BC250_WDDM* wddm, LARGE_INTEGER due)
{
    // ExSetTimer uses 100 ns units for both arguments. Keep GetScanLine in
    // phase with the nominal software source. Hardware V_UPDATE still wins.
    if (wddm->Ps4VsyncTimer) {
        const LONGLONG period = (10000000ll + BC250_WDDM_VSYNC_HZ / 2) / BC250_WDDM_VSYNC_HZ;
        ExSetTimer(wddm->Ps4VsyncTimer, -period, period, NULL);
    } else KeSetTimerEx(&wddm->VSyncTimer, due, BC250_WDDM_VSYNC_MS, &wddm->VSyncDpc);
}

static void Ps4CancelVsyncTimer(BC250_WDDM* wddm)
{
    if (wddm->Ps4VsyncTimer) ExCancelTimer(wddm->Ps4VsyncTimer, NULL);
    else KeCancelTimer(&wddm->VSyncTimer);
}

static void WddmVSyncArm(''')
    start = code.index('    // ps4: the period is 16 ms')
    end = code.index('    else\n        GuardLog("wddm: software vsync off', start)
    code = code[:start]+'''    if (On)
        GuardLog("wddm: software vsync on, high resolution %u, target %u",
                 (ULONG)(wddm->Ps4VsyncTimer != NULL), (ULONG)wddm->VSyncTargetId);
'''+code[end:]
    return replace(code, '    period = (frequency.QuadPart > 0) ? ((ULONGLONG)frequency.QuadPart * BC250_WDDM_VSYNC_MS) / 1000 : 0;', '''    period = frequency.QuadPart <= 0 ? 0 : wddm->Ps4VsyncTimer ?
        (ULONGLONG)frequency.QuadPart / BC250_WDDM_VSYNC_HZ :
        ((ULONGLONG)frequency.QuadPart * BC250_WDDM_VSYNC_MS) / 1000;''')


def flip_evidence(code, replace):
    return replace(code, 'LONG LiverpoolFlipCount(void)', '''// At most once a second in the passive startup worker. Unlike the VSync
// report's bounded retry policy, a stuck pending bit is not display proof.
// Reuse the existing DCE8 update register and masks from LiverpoolFlipPending.
BOOLEAN Ps4FlipSettled(_Inout_ BC250_DEVICE* Device, ULONGLONG card)
{
    LVP_HW* hw = Hw(Device);
    if (!hw || !hw->Mmio || !card || LiverpoolFlipScanned() != card) return FALSE;
    const ULONG update = LvpRead(hw, LVP_mmGRPH_UPDATE);
    return !(update & (LVP_GRPH_SURFACE_UPDATE_PENDING | LVP_GRPH_UPDATE_LOCK)) &&
        LiverpoolFlipScanned() == card;
}

LONG LiverpoolFlipCount(void)''')


def primary(code, replace):
    # Only one passive flip worker may run at a time. Periodic refresh of an
    # unchanged primary can maintain the image but cannot prove new frames.
    code = replace(code, 'static EX_RUNDOWN_REF g_LvpFlipReferences;', '''extern BOOLEAN Ps4FlipSettled(BC250_DEVICE*,ULONGLONG);
static volatile LONG Ps4LastPrimarySequence;
static void Ps4PresentedPrimary(BC250_DEVICE* device, BC250_WDDM* wddm, LONG sequence, LONGLONG card)
{
    if (!(sequence & 1) && sequence != InterlockedCompareExchange(&Ps4LastPrimarySequence, 0, 0) && card &&
        card == InterlockedCompareExchange64(&wddm->PrimaryAddress.QuadPart, 0, 0) &&
        sequence == InterlockedCompareExchange(&wddm->PrimarySequence, 0, 0) && !WddmStopping(wddm)) {
        InterlockedExchange(&Ps4LastPrimarySequence, sequence);
        LiverpoolPresented(device);
    }
}
static EX_RUNDOWN_REF g_LvpFlipReferences;''')
    code = replace(code, '    ExInitializeRundownProtection(&g_LvpFlipReferences);', '''    Ps4LastPrimarySequence = -1;
    ExInitializeRundownProtection(&g_LvpFlipReferences);''')
    # A DWM primary can be republished at the same address. Suppress a
    # redundant maintenance copy only when that exact generation completed.
    kick = code.index('static void WddmLiverpoolFlipKick(_In_ BC250_DEVICE* Device, _In_ BC250_WDDM* Wddm)\n{')
    part = code[kick:]
    part = replace(part, '    const ULONGLONG now = KeQueryInterruptTime();\n    const LONGLONG card =', '''    const ULONGLONG now = KeQueryInterruptTime();
    const LONG sequence = InterlockedCompareExchange(&Wddm->PrimarySequence, 0, 0);
    const LONGLONG card =''')
    part = replace(part, '    // The primary went away (WddmPrimaryInvalidate', '''    if ((sequence & 1) || sequence != InterlockedCompareExchange(&Wddm->PrimarySequence, 0, 0)) return;
    // The primary went away (WddmPrimaryInvalidate''')
    part = replace(part, '    } else if (card == InterlockedCompareExchange64(&g_LvpFlipCopyLast, 0, 0) && now - last < LVP_FLIP_COPY_REFRESH_MS * 10000ull)', '''    } else if (sequence == InterlockedCompareExchange(&Ps4LastPrimarySequence, 0, 0) &&
               card == InterlockedCompareExchange64(&g_LvpFlipCopyLast, 0, 0) &&
               now - last < LVP_FLIP_COPY_REFRESH_MS * 10000ull)''')
    code = code[:kick]+part
    first = code.index('static VOID WddmLiverpoolFlipCopyWork(')
    last = code.index('\nout:', first)
    work = code[first:last]
    work = replace(work, '    card = InterlockedCompareExchange64(', '''    const LONG sequence = InterlockedCompareExchange(&wddm->PrimarySequence, 0, 0);
    if (sequence & 1) goto out;
    card = InterlockedCompareExchange64(''')
    work = replace(work, '{ LiverpoolPresented(device); goto out; }', '''{
        if (Ps4FlipSettled(device, (ULONGLONG)card)) LiverpoolPresented(device);
        goto out;
    }''')
    assert work.count('LiverpoolPresented(device);') == 3
    return code[:first]+work.replace('LiverpoolPresented(device);','Ps4PresentedPrimary(device, wddm, sequence, card);')+code[last:]


def visibility(code, replace):
    # Keep requested D0 VSync while hidden. Admission of scanout work is a
    # separate decision, including work that waited behind another blit.
    active = "Device->Started && Device->ModeActive && Device->SourceVisible && Ps4Power == PowerDeviceD0"
    code = replace(code, "    if (!Device->Liverpool || !Device->FullWddm) return;",
                   "    if (!Device->Liverpool || !Device->FullWddm || !("+active+")) return;")
    start = code.index("static VOID WddmLiverpoolFlipCopyWork(")
    end = code.index("// From WddmFlipPublish", start)
    part = code[start:end]
    part = replace(part, "    if (wddm == NULL || WddmStopping(wddm) || framebuffer == NULL",
                   "    if (!device->Started || !device->ModeActive || !device->SourceVisible || Ps4Power != PowerDeviceD0 ||\n"
                   "        wddm == NULL || WddmStopping(wddm) || framebuffer == NULL")
    part = replace(part, "    const BOOLEAN copied = !WddmStopping(wddm) && path == Ps4ScanCopy",
                   "    const BOOLEAN copied = device->Started && device->ModeActive && device->SourceVisible &&\n"
                   "        Ps4Power == PowerDeviceD0 && !WddmStopping(wddm) && path == Ps4ScanCopy")
    code = code[:start]+part+code[end:]
    start = code.index("static void WddmLiverpoolFlipProgram(_Inout_ BC250_DEVICE* Device, _In_ BC250_WDDM* Wddm)\n{")
    end = code.index("// From the software VSync DPC", start)
    part = code[start:end]
    part = replace(part, "    if (card != 0 && post->Width != 0",
                   "    if (!("+active+")) return;\n\n    if (card != 0 && post->Width != 0")
    code = code[:start]+part+code[end:]
    # Hidden redirected allocations must still receive their contents. Only
    # the extra scanout mirror and the implicit GOP destination are suppressed.
    code = replace(code, "    BOOLEAN deferred = device->Liverpool &&",
                   "    const BOOLEAN sourceVisible = device->Started && device->ModeActive && device->SourceVisible &&\n"
                   "                                  Ps4Power == PowerDeviceD0;\n"
                   "    if (!sourceVisible && raw[8] == 0) return FALSE;\n"
                   "    BOOLEAN deferred = device->Liverpool &&")
    code = replace(code, "const BOOLEAN mirror = primary && LiverpoolFlipScanned() == 0;",
                   "const BOOLEAN mirror = sourceVisible && primary && LiverpoolFlipScanned() == 0;")
    code = replace(code, "if (ok && destinationPrimary && LiverpoolFlipScanned() != 0)",
                   "if (ok && destinationPrimary && (!sourceVisible || LiverpoolFlipScanned() != 0))")
    code = replace(code, "const BOOLEAN mirrorPost = destinationPrimary &&",
                   "const BOOLEAN mirrorPost = sourceVisible && destinationPrimary &&")
    # Direct flips already run under WddmSection. Publish hidden state and
    # restore the firmware address under that same interrupt synchronization.
    return replace(code, "// E5 (section 7.2, E5 steps 1 to 3)", '''static BOOLEAN Ps4HideLegacyLocked(_In_ PVOID Context)
{
    BC250_DEVICE* device = (BC250_DEVICE*)Context;
    device->SourceVisible = FALSE;
    if (device->Liverpool) LiverpoolFlipToFirmware(device);
    return TRUE;
}

NTSTATUS Ps4HideLegacy(_Inout_ BC250_DEVICE* Device)
{
    if (Device->FullWddm) return WddmSection(Device, Ps4HideLegacyLocked, Device);
    (void)Ps4HideLegacyLocked(Device);
    return STATUS_SUCCESS;
}

// E5 (section 7.2, E5 steps 1 to 3)''')


def blanking(code, replace):
    code = replace(code, 'static NTSTATUS SetVisibilityCore(', '''extern BOOLEAN Ps4FrameCopyUnsafe(void);
extern NTSTATUS Ps4HideLegacy(BC250_DEVICE* Device);

// StartHealth is already held by the visibility DDI. Follow the existing
// StartHealth -> scanout mutex -> interrupt section order, with no waits or
// memory clearing inside the synchronized callback. A lost SDMA fence keeps
// ownership of the framebuffer until recovery.
static NTSTATUS Ps4BlankLegacy(_Inout_ BC250_DEVICE* device)
{
    NTSTATUS status;
    DcnScanoutLock(device);
    if (device->Liverpool && Ps4FrameCopyUnsafe()) status=STATUS_IO_TIMEOUT;
    else if (device->FullWddm && Ps4Power != PowerDeviceD0) status=STATUS_DEVICE_NOT_READY;
    else {
        status=Ps4HideLegacy(device);
        if (NT_SUCCESS(status)) RtlZeroMemory(device->Framebuffer, device->FramebufferLength);
    }
    DcnScanoutUnlock(device);
    return status;
}

static NTSTATUS SetVisibilityCore(''')
    return replace(code, '''        // Liverpool with a page flip in effect: the black picture is the firmware's surface, so the CRTC goes back to it.
        if (device->Liverpool) LiverpoolFlipToFirmware(device);
        RtlZeroMemory(device->Framebuffer, device->FramebufferLength); // legacy no-MMIO display-only fallback''',
                   '        status=Ps4BlankLegacy(device);')


def teardown(code, replace, display_only):
    # Preserve the firmware surface on a plain stop. On release, clear it
    # only after WDDM work has drained and before unmapping the display.
    safe = '!GlUnsafe()' if display_only else '!Ps4FrameCopyUnsafe()'
    decl = '' if display_only else 'extern BOOLEAN Ps4FrameCopyUnsafe(void);\n'
    code = replace(code, 'NTSTATUS LiverpoolStopDevice(_Inout_ BC250_DEVICE* Device)',
                   decl+'static NTSTATUS Ps4Stop(_Inout_ BC250_DEVICE* Device, BOOLEAN release)')
    code = replace(code, '    if (wasStarted) Ps4RecordStart(Device, Ps4Stopped, STATUS_SUCCESS);\n', '')
    code = replace(code, '''    Device->PresentSeen = FALSE;
    DisplayUnmapFramebuffer(Device);''', '''    Device->PresentSeen = FALSE;
    if (wasStarted) Ps4RecordStart(Device, Ps4Stopped, STATUS_SUCCESS);
    if (release && Device->Framebuffer && Device->FramebufferLength && '''+safe+''')
        RtlZeroMemory(Device->Framebuffer, Device->FramebufferLength);
    DisplayUnmapFramebuffer(Device);''')
    code = replace(code, '// The screen is kept:', '''NTSTATUS LiverpoolStopDevice(_Inout_ BC250_DEVICE* Device)
{
    return Ps4Stop(Device,FALSE);
}

// The screen is kept:''')
    return replace(code, '''    // WDDM 1.2: the surface on screen is black when the next owner takes it.
    if (Device->Framebuffer != NULL && Device->FramebufferLength != 0)
        RtlZeroMemory(Device->Framebuffer, Device->FramebufferLength);
    (void)LiverpoolStopDevice(Device);''', '''    (void)Ps4Stop(Device,TRUE);
    if (!('''+safe+''')) return STATUS_IO_TIMEOUT;''')


def apply(name, code, replace, display_only):
    if name == 'liverpool_hw.c':
        return replace(code, '''    if (!Quiet) LvpWddmRelease(Hw);     // the paging node's memory, now that SDMA no longer reads it
    LvpGfxStop(Hw, Quiet);''', '''    LvpGfxStop(Hw, Quiet);
    // Node0Fence also serves GFX waits and completion writes. The bounded
    // WDDM drain can expire with those packets still pending.
    if (!Quiet) LvpWddmRelease(Hw);''')
    if name == 'liverpool_wddm.c': return flip_evidence(code, replace)
    if name == 'liverpool_ih.c': return interrupts(code, replace)
    if name == 'wddm.c':
        code = timers(code, replace)
        return code if display_only else visibility(primary(code, replace), replace)
    if name == 'display.c' and not display_only: return blanking(code, replace)
    if name == 'liverpool.c':
        code = teardown(code, replace, display_only)
        if display_only:
            code = replace(code, '''    GlConfirmed();
    InteropStartConfirmed(Device);''', '')
            code = replace(code, '        Ps4RecordStart(Device, NT_SUCCESS(confirmed)', '''        if (NT_SUCCESS(confirmed)) {
            GlConfirmed();
            InteropStartConfirmed(Device);
        }
        Ps4RecordStart(Device, NT_SUCCESS(confirmed)''')
        code = replace(code, '    ULONGLONG now;\n\n    if (KeGetCurrentIrql() != PASSIVE_LEVEL) return;', '''    ULONGLONG now;

    if (!Device->Started || !Device->ModeActive || !Device->SourceVisible ||
        Ps4Power != PowerDeviceD0 || KeGetCurrentIrql() != PASSIVE_LEVEL) return;''')
        code = replace(code, 'static ULONGLONG g_FirstPresent;', '''static int Ps4MayConfirm(ULONG count, ULONGLONG elapsed)
{
    return count >= LIVERPOOL_CONFIRM_PRESENTS && elapsed >= (ULONGLONG)LIVERPOOL_CONFIRM_SECONDS * 10000000ull;
}
static ULONGLONG g_FirstPresent;''')
        start = code.index('    // 32 presents over 60 s')
        end = code.index('    // Once per start',start)
        return code[:start]+'''    // Elapsed time cannot substitute for completed display work.
    if (!Ps4MayConfirm(g_Presents, now - g_FirstPresent)) return;
'''+code[end:]
    return code
