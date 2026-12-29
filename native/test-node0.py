"""Simulate complete generated node-0 GFX/SDMA submission on the Windows host."""
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory


root = Path(__file__).resolve().parents[1]
build = root / 'build'
clang = build / 'llvm-mingw-20261215-ucrt-x86_64/bin/clang.exe'


def function(source, signature):
    start = source.index(signature)
    opened = source.index('{', start)
    depth, end = 1, opened + 1
    while depth:
        depth += (source[end] == '{') - (source[end] == '}')
        end += 1
    return source[start:end] + '\n'


def check(source, work):
    tree = source.parent / 'tree/driver/kmd'
    if not tree.is_dir():
        tree = build / 'base/driver/kmd'

    def read(name):
        generated = source / name
        return (generated if generated.exists() else tree / name).read_text()

    frame = read('liverpool_wddm.c')
    unit = function(read('liverpool_hw.c'), 'BOOLEAN LvpRingSubmit(')
    unit += function(read('liverpool_gmc.c'), 'void LvpGartFlush(')
    for name in ('static ULONG LvpCopyVmid(', 'static void LvpCopyPump(',
                 'static NTSTATUS Node0SubmitCopy(', 'NTSTATUS Ps4Node0Submit(',
                 'BOOLEAN LiverpoolNode0Fence('):
        unit += function(frame, name)
    # Keep the complete GFX tail, including both its final fence and publication.
    assert 'n += LvpEmitVmFlush(' in unit and 'hw->Node0Root = RootPhysical;' in unit
    config = read('liverpool.h')
    definitions = []
    for name, text in (('LVP_VM_ROOT_BITS', config), ('LVP_VM_VA_BITS', config),
                       ('LVP_NODE0_VMID', frame)):
        definitions.append(re.search(r'^#define ' + name + r'\s+[^\r\n]+', text, re.M)[0])
    (work / 'node0-config.inc').write_text('\n'.join(definitions) + '\n')
    (work / 'node0-functions.inc').write_text(unit)
    exe = work / 'node0.exe'
    subprocess.run([clang, '-std=c11', '-Wall', '-Werror', '-Wno-unused-function',
                    '-O2', '-I' + str(work), '-I' + str(tree),
                    root / 'native/test-node0.c', '-o', exe], check=True)
    print('Generated node 0 from ' + str(source.relative_to(root)), flush=True)
    subprocess.run([exe], check=True, timeout=20)


if __name__ == '__main__':
    sources = [Path(sys.argv[1]).resolve()] if len(sys.argv) > 1 else [
        build / 'family/source', build / 'pro3d/source']
    with TemporaryDirectory(dir=build, prefix='test-node0-') as temporary:
        work = Path(temporary)
        for index, source in enumerate(sources):
            folder = work / str(index)
            folder.mkdir()
            check(source, folder)
