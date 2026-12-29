"""Exercise generated teardown with the real engine stop and buffer release code."""
from pathlib import Path
import runpy
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
build = root / 'build'
base = build / 'base'
clang = build / 'llvm-mingw-20261215-ucrt-x86_64/bin/clang.exe'


def function(code, name):
    start = code.index(name)
    return code[start:code.index('\n}', start) + 2] + '\n'


def check(folder, tree):
    kmd = tree / 'driver/kmd'

    def source(name):
        variant = folder / name
        return (variant if variant.exists() else kmd / name).read_text()

    gfx = source('liverpool_gfx.c')
    sdma = source('liverpool_sdma.c')
    body = function(gfx, 'static void CpHalt(')
    body += function(sdma, 'static void SdmaHalt(')
    body += function(gfx, 'void LvpGfxStop(')
    body += function(sdma, 'void LvpSdmaStop(')
    body += function(source('liverpool_wddm.c'), 'void LvpWddmRelease(')
    body += function(source('liverpool_hw.c'), 'static void Teardown(')
    (folder / 'teardown.inc').write_text(body)
    exe = folder / 'teardown.exe'
    subprocess.run([clang, '-std=c11', '-Wall', '-Werror', '-O2',
                    '-I' + str(kmd), '-I' + str(folder),
                    root / 'native/test-teardown.c', '-o', exe], check=True)
    subprocess.run([exe], check=True, timeout=10)


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(dir=build, prefix='test-teardown-') as tmp:
        work = Path(tmp)
        shutil.copytree(root / 'native', work / 'native',
                        ignore=shutil.ignore_patterns('*.patch', '__pycache__'))
        generate = runpy.run_path(str(work / 'native/family.py'))['generate']
        for variant in ('family', 'pro', 'pro3d'):
            obj = work / variant
            obj.mkdir()
            tree = base
            if variant == 'pro3d':
                tree = obj / 'tree'
                shutil.copytree(base / 'driver/kmd', tree / 'driver/kmd')
            folder = generate(work, tree, obj, variant == 'pro')
            if variant == 'pro3d':
                runpy.run_path(str(work / 'native/render.py'))['generate'](work, tree, folder)
            print(variant, flush=True)
            check(folder, tree)
