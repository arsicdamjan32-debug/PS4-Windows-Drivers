"""Run the generated crash-record confirmation paths without registry or GPU access."""
from pathlib import Path
import runpy
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
clang = root/'build/llvm-mingw-20261215-ucrt-x86_64/bin/clang.exe'


def function(source, signature):
    start = source.index(signature)
    opened = source.index('{', start)
    depth = 1
    end = opened + 1
    while depth:
        depth += (source[end] == '{') - (source[end] == '}')
        end += 1
    return source[start:end] + '\n'


def check(folder, display_only=False):
    hw = (folder/'liverpool_hw.c').read_text()
    boot = (folder/'liverpool.c').read_text()
    unit = ''
    if not display_only:
        unit += function(hw, 'static NTSTATUS RecordClear(void)')
        unit += function(hw, 'NTSTATUS Ps4ConfirmStageRecord(')
        unit += function(hw, 'void LiverpoolStageConfirm(')
    unit += function(hw, 'BOOLEAN LiverpoolEntryFullTable(')
    guard_file = folder/'guard.c'
    guard = (guard_file if guard_file.exists() else root/'build/base/driver/kmd/guard.c').read_text()
    if 'void Ps4RetainStartCount(' in guard:
        unit += function(guard, 'void Ps4RetainStartCount(')
    unit += function(guard, 'static void GuardStartConfirmed(void)\n{')
    unit += function(guard, 'NTSTATUS GuardConfirmStartDurable(')
    unit += function(guard, 'void GuardReleaseStart(')
    unit += function(guard, 'NTSTATUS GuardCheckAndCountStart(')
    start = boot.index('    // Once per start, whatever the registry answers:')
    block = function('void ObserveConfirmation(BC250_DEVICE* Device)\n' + boot[boot.index('    {', start):], 'void ObserveConfirmation(')
    (folder/'stage-record.inc').write_text(unit + block)
    exe = folder/'stage-record.exe'
    options = ['-DPS4_DOD_TEST'] if display_only else []
    subprocess.run([clang, '-std=c11', '-Wall', '-Werror', '-Wno-unused-function', '-O2', *options,
                    '-I'+str(folder), root/'native/test-stage-record.c', '-o', exe], check=True)
    subprocess.run([exe], check=True, timeout=10)


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(dir=root/'build') as tmp:
        work = Path(tmp)
        shutil.copytree(root/'native', work/'native', ignore=shutil.ignore_patterns('*.patch', '__pycache__'))
        generate = runpy.run_path(str(work/'native/family.py'))['generate']
        for variant in ('family', 'pro3d', 'pro'):
            obj = work/variant
            obj.mkdir()
            folder = generate(work, root/'build/base', obj, variant == 'pro')
            if variant == 'pro3d':
                source = obj/'tree'
                kmd = source/'driver/kmd'
                kmd.mkdir(parents=True)
                for name in ('liverpool_regs.h', 'liverpool_constants.c'):
                    shutil.copy2(root/'build/base/driver/kmd'/name, kmd/name)
                runpy.run_path(str(work/'native/render.py'))['generate'](work, source, folder)
            check(folder, variant == 'pro')
