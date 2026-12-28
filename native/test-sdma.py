"""Exercise generated Liverpool paging, Present admission and timeout paths off-console."""
from pathlib import Path
import subprocess as sp
import sys
from tempfile import TemporaryDirectory

native=Path(__file__).resolve().parent
build=native.parent/'build'
source=Path(sys.argv[1]) if len(sys.argv)>1 else build/'family/source'
clang=build/'llvm-mingw-20261215-ucrt-x86_64/bin/clang.exe'


def function(code,signature):
    start=code.index(signature)
    return code[start:code.index('\n}',start)+2]+'\n'


def run(folder,name):
    exe=folder/(name+'.exe')
    sp.run([clang,'-std=c11','-O2','-I',folder,'-I',native,'-I',build/'base/driver/kmd',
            native/(name+'.c'),'-o',exe],check=True,cwd=folder)
    sp.run([exe],check=True,cwd=folder)


with TemporaryDirectory(dir=build,prefix='test-sdma-') as tmp:
    folder=Path(tmp)
    paging=(source/'liverpool_paging.c').read_text()
    (folder/'paging-test.inc').write_text(function(paging,'NTSTATUS LvpPagingTest('))
    run(folder,'test-sdma-paging')
    wddm=(source/'wddm.c').read_text()
    frame=(source/'liverpool_wddm.c').read_text()
    gfx=(source/'gfx.c').read_text()
    assert 'LiverpoolMarkCopyIb(' not in wddm and 'hw->CopyIbVa ==' not in frame
    assert '&identity, &seq, &vmid, CopyDwords);' in function(wddm,'static BOOLEAN WddmSubmitHardware(')
    assert 'SizeBytes, Seq, CopyDwords);' in function(gfx,'NTSTATUS Ps4SubmitIb(')
    assert 'FenceId, Node, HipId, 0);' in wddm and 'node, "kernel", 0)' in wddm
    assert 'node,"present",copyDwords)' in wddm and 'Ps4PresentWords(' in wddm
    (folder/'submit-retry.inc').write_text(function(wddm,'static BOOLEAN WddmSubmitHeldHardware('))
    dispatch=function(frame,'NTSTATUS Ps4Node0Submit(')
    (folder/'node0-route.inc').write_text(dispatch[:dispatch.index('    done = ')]+'    return STATUS_GFX;\n}\n')
    run(folder,'test-sdma-submit')
    (folder/'present-blit.inc').write_text(function(wddm,'static BOOLEAN Ps4FullRow(')+
        function(wddm,'static BOOLEAN WddmPresentBlitOwned(')+
        function(wddm,'static BOOLEAN WddmPresentBlit(_In_'))
    (folder/'flip-worker.inc').write_text(function(wddm,'static VOID WddmLiverpoolFlipCopyWork('))
    run(folder,'test-sdma-blit')
    present=wddm[wddm.index('if (!WddmPresentBlit(context, &present))'):]
    assert present.index('WddmFailSubmission(')<present.index('return STATUS_SUCCESS;')<present.index('WddmCompleteSoftware(')
    assert 'g_BltPresentAt' not in wddm and 'blit timing over 120' not in wddm
    assert 'LvpRingReset(' not in function(frame,'BOOLEAN LiverpoolSdmaRecover(')
    assert 'if (!GfxLiverpoolPagingRecover(Device)' in wddm
    assert 'if (!NT_SUCCESS(status)) return FALSE;' in function(frame,'BOOLEAN LiverpoolNode0Recover(')
    (folder/'recover.inc').write_text(function(frame,'BOOLEAN Ps4FrameCopyUnsafe(')+
        function(frame,'BOOLEAN Ps4SdmaRecoveryNeeded(')+function(frame,'static void Ps4CancelDeferredCopies(')+
        function(frame,'BOOLEAN LiverpoolSdmaRecover(')+function(frame,'BOOLEAN LiverpoolNode0Recover(')+
        function(gfx,'BOOLEAN GfxLiverpoolPagingRecover('))
    run(folder,'test-sdma-recover')
    sdma=(source/'liverpool_sdma.c').read_text()
    resume=function(sdma,'NTSTATUS LvpSdmaResume(')
    assert resume.index('SdmaHalt(Hw);')<resume.index('if (!SdmaSoftReset(Hw))')<resume.index('return STATUS_DEVICE_HARDWARE_ERROR;')<resume.index('LvpRingReset(')
    assert resume.index('LvpRingReset(')<resume.index('SdmaRingTests(Hw)')<resume.index('Hw->SdmaRunning = TRUE;')
    print('PASS generated SDMA recovery sequencing and failure propagation')
