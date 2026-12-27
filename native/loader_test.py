"""Run from VS 2022 x64 after native/loader.cmd, or x86 with --wow after native/loader32.cmd.

The test wrapper simulates a missing or malformed System32 loader in a temporary
folder. No system files, registration or game files are changed. --gpu requires
an installed Vulkan-capable hardware driver and checks a full host readback.
"""
import argparse
from hashlib import sha256
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT/'build/loader'
WRAPPER = r"""
#include "Vulkan.cpp"
int wmain(int argc, wchar_t** argv) {
    if (argc != 3) return 2;
    wchar_t msg[512]{};
    int ok = VulkanProbe{}.run(argv[2][0]==L'1',msg,argv[1]);
    wprintf(L"%ls\n",msg);
    if (wcsstr(systemLoaderIssue(ERROR_MOD_NOT_FOUND,FILE_ATTRIBUTE_NORMAL,0),L"dependency")==nullptr)
        return 3;
    return ok ? 0 : 1;
}
"""


def test(folder, gpu, wow):
    harness = folder/'check.cpp'
    harness.write_text(WRAPPER)
    exe = folder/'check.exe'
    subprocess.run(['cl', '/nologo', '/W4', '/WX', '/std:c++17', '/O2', '/MT', '/EHsc',
                    '/I'+str(ROOT/'src'), '/I'+str(ROOT/'build/base/driver/kmd'),
                    '/I'+str(ROOT/'build/mesa-pro/mesa/include'), str(harness), 'advapi32.lib','user32.lib'],
                   cwd=folder, check=True)
    loader = WORK/('panel32' if wow else 'panel')/'vulkan-1.dll'
    pin = bytes(int(x,16) for x in re.findall(r'0x([\da-f]{2})', (ROOT/'native'/('loader_hash32.h' if wow else 'loader_hash.h')).read_text()))
    assert sha256(loader.read_bytes()).digest() == pin
    path = folder/'simulated-system32/vulkan-1.dll'
    path.parent.mkdir()
    local = folder/'Vulkan/vulkan-1.dll'
    local.parent.mkdir()
    # An unverified copy in the working directory must never qualify.
    cwd = folder/'cwd'
    cwd.mkdir()
    shutil.copyfile(loader,cwd/loader.name)

    def check(code, *fragments, host=False):
        probe = subprocess.run([str(exe), str(path), '1' if host else '0'], cwd=cwd,
                               capture_output=True, text=True, timeout=50, errors='replace')
        print(probe.stdout.strip())
        if probe.returncode != code or any(x not in probe.stdout for x in fragments):
            raise RuntimeError((code, fragments, probe.returncode, probe.stdout, probe.stderr))

    check(1,'is missing','Windows 126','Extract Panel')
    path.write_bytes(b'wrong format')
    check(1,'invalid or the wrong architecture','Windows 193')
    path.unlink()
    local.write_bytes(loader.read_bytes()+b'x')
    check(1,'is missing','verification failed')
    shutil.copyfile(loader,local)
    if gpu:
        check(0,'Panel-only loader','GPU readback passed','4 draws and presents / 230400 pixels verified','Windows 126','Runtime for games',host=True)
        shutil.copyfile(loader,path)
        local.write_bytes(b'wrong format')
        check(0,'GPU readback passed','4 draws and presents / 230400 pixels verified',host=True)
    print('PASS Vulkan loader diagnostics, pin and search path')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--gpu', action='store_true')
    parser.add_argument('--wow', action='store_true')
    args = parser.parse_args()
    with TemporaryDirectory(dir=WORK) as folder:
        test(Path(folder), args.gpu, args.wow)
