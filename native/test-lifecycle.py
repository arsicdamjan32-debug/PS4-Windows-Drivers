"""Exercise generated interrupt handling, timer ownership and display confirmation without hardware."""
from pathlib import Path
import subprocess
import runpy
import tempfile

root = Path(__file__).resolve().parents[1]
build = root/'build'
kmd = build/'base/driver/kmd'
clang = build/'llvm-mingw-20261215-ucrt-x86_64/bin/clang.exe'


def span(source, first, last):
    i = source.index(first)
    return source[i:source.index(last, i)]


def check(folder):
    ih = (folder/'liverpool_ih.c').read_text()
    wddm = (folder/'wddm.c').read_text()
    display = (folder/'display.c').read_text()
    boot = (folder/'liverpool.c').read_text()
    assert 'while (Hw->IhRptr != wptr)' not in ih, 'Unbounded IH drain under spin lock'
    assert 'ExSetTimerResolution(' not in wddm, 'Global clock request in VSync path'
    assert wddm.count('Ps4SetVsyncTimer(wddm, due);') == 2, 'Arm and D0 resume must agree'
    assert wddm.count('Ps4CancelVsyncTimer(wddm);') == 4, 'Missing timer cancellation'
    assert wddm.index('ExAllocateTimer(') < wddm.index('InterlockedExchangePointer(&Device->Wddm,wddm);')
    stop = wddm[wddm.index('void WddmStop('):]
    assert stop.index('KeReleaseSpinLock(&wddm->Lock, irql);', stop.index('wddm->Stopping = TRUE;')) < stop.index('ExDeleteTimer(') < stop.index('InterlockedExchangePointer(&Device->Wddm, NULL);')
    assert 'ExDeleteTimer(wddm->Ps4VsyncTimer, TRUE, TRUE, NULL)' in stop
    on_skip = 'GlUnsafe() ? STATUS_IO_TIMEOUT : STATUS_SUCCESS' if 'GlCanCopy(' in display else 'STATUS_SUCCESS'
    assert 'if (!CopyUpdates(device, Present)) return '+on_skip+';' in display
    assert 'now - g_FirstPresent < 2ull' not in boot
    assert 'Ps4MayConfirm(' in boot
    release=boot[boot.index('static NTSTATUS Ps4Stop('):boot.index('NTSTATUS LiverpoolStopAndRelease(')]
    assert release.index('WddmStop(Device)') < release.index('LiverpoolStageStop(Device)') < release.index('Ps4RecordStart(Device, Ps4Stopped') < release.index('RtlZeroMemory(Device->Framebuffer') < release.index('DisplayUnmapFramebuffer(Device)')
    assert 'if (!Device->Started || !Device->ModeActive || !Device->SourceVisible' in boot
    if 'GlConfirmed();' in boot:
        assert boot.index('if (NT_SUCCESS(confirmed))') < boot.index('GlConfirmed();') < boot.index('InteropStartConfirmed(Device);')
    assert 'Ps4TryTimerTick(' in wddm
    if 'Ps4ObservePresentation(' in boot:
        assert 'Ps4PresentedPrimary(' in wddm and 'Ps4LastPrimarySequence' in wddm
    (folder/'lifecycle.inc').write_text(span(ih, 'void LvpIhDrain(', 'void LvpIhStop(') +
        span(wddm, 'static BOOLEAN Ps4TryTimerTick(', 'static void WddmVSyncDpcRoutine(') +
        span(wddm, 'void WddmLiverpoolVBlank(', '// On while a source is visible') +
        (('#define CHECK_PRIMARY 1\n'+span(wddm, 'static volatile LONG Ps4LastPrimarySequence;', 'static EX_RUNDOWN_REF g_LvpFlipReferences;')) if 'Ps4PresentedPrimary(' in wddm else '') +
        ((span(wddm, 'static void WddmLiverpoolFlipKick(_In_ BC250_DEVICE* Device, _In_ BC250_WDDM* Wddm)\n{',
               '// PASSIVE_LEVEL after the last VSync DPC').replace('#pragma warning(suppress: 4996)', '')) if 'Ps4PresentedPrimary(' in wddm else '') +
        span(wddm, 'static void Ps4SetVsyncTimer(', 'static void WddmVSyncArm(') +
        span(boot, 'static int Ps4MayConfirm(', 'static ULONGLONG g_FirstPresent;'))
    exe = folder/'lifecycle.exe'
    subprocess.run([clang,'-std=c11','-Wall','-Werror','-O2','-I'+str(kmd),'-I'+str(folder),
                    root/'native/test-lifecycle.c','-o',exe],check=True)
    subprocess.run([exe],timeout=10,check=True)


if __name__=='__main__':
    # Use a private output for the generated patch as well as all test binaries.
    import shutil
    with tempfile.TemporaryDirectory(dir=build) as tmp:
        work = Path(tmp)
        shutil.copytree(root/'native',work/'native',ignore=shutil.ignore_patterns('*.patch','__pycache__'))
        generate = runpy.run_path(str(work/'native/family.py'))['generate']
        for variant in ('family','pro'):
            obj = work/variant
            obj.mkdir()
            check(generate(work,build/'base',obj,variant=='pro'))
