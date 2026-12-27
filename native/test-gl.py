"""Smoke-test only private build outputs, never files in the game or system folders."""
import ctypes
from ctypes import wintypes
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


targets = Path("src/gallium/targets").resolve()
bridge = ctypes.CDLL(str(targets / "d3d10umd/bc250d3d_radeonsi.dll"))
present = bridge.WindowBridgePresentLinear
present.argtypes = [ctypes.c_void_p, ctypes.c_ulonglong] + [ctypes.c_uint] * 5
present.restype = ctypes.c_long
for args in [(0, 4096, 2, 1, 8, 0), (1, 1, 2, 1, 8, 0), (1, 4096, 2, 1, 4, 0),
             (1, 4096, 0x40000001, 1, 4, 0), (1, 2**64 - 4096, 2, 1024, 8, 0),
             (1, 4096, 2, 1, 8, 2)]:
    if present(*args, 0) & 0xffffffff != 0x80070057:
        raise RuntimeError(f"Bridge did not reject malformed frame {args}")
print("PASS bridge rejects invalid window, address, dimensions, pitch, wraparound and format", flush=True)

# Exercise the installed ICD API without the app-local frontend. Force software
# here so the build test cannot initialize hardware, even on a real console.
os.environ["LIBGL_ALWAYS_SOFTWARE"] = "1"
os.environ["GALLIUM_DRIVER"] = "radeonsi"
icd = ctypes.WinDLL(str(targets / "wgl/ps4gpu_gl.dll"))
stats = icd.PS4WglPresentCount
stats.argtypes = [ctypes.c_uint]
stats.restype = ctypes.c_uint
assert stats(0)==0x50534701 and all(stats(i)==0 for i in range(1,7))
assert stats(7)==0xffffffff and stats(0xffffffff)==0xffffffff
print("PASS WGL counter version, clean process and selector bounds",flush=True)
formats = icd.DrvDescribePixelFormat
formats.argtypes = [wintypes.HDC, ctypes.c_int, ctypes.c_uint, ctypes.c_void_p]
formats.restype = ctypes.c_int
user = ctypes.WinDLL("user32.dll")
user.GetDC.argtypes = [wintypes.HWND]
user.GetDC.restype = wintypes.HDC
user.ReleaseDC.argtypes = [wintypes.HWND, wintypes.HDC]
dc = user.GetDC(None)
if not dc:
    raise RuntimeError("GetDC failed")
try:
    count = formats(dc, 1, 0, None)
    if count <= 0:
        raise RuntimeError("No ICD pixel formats with LIBGL_ALWAYS_SOFTWARE=1")
    print(f"PASS standalone ICD software override exposes {count} pixel formats", flush=True)
finally:
    user.ReleaseDC(None, dc)

with tempfile.TemporaryDirectory(dir=Path.cwd()) as temp:
    for dll in ["libgl-gdi/opengl32.dll", "wgl/ps4gpu_gl.dll"]:
        shutil.copy2(targets / dll, temp)
    source = Path(__file__).with_suffix(".cpp").resolve()
    subprocess.run(["cl.exe", "/nologo", "/O2", "/MT", "/EHsc", "/std:c++17", str(source),
                    "opengl32.lib", "gdi32.lib", "user32.lib"], cwd=temp, check=True)
    # The private recovery pair must stay on the CPU even if the game requested a GPU.
    env = dict(os.environ, LIBGL_ALWAYS_SOFTWARE="0", GALLIUM_DRIVER="radeonsi")
    for mode in ["direct", "gdi"]:
        if mode == "direct":
            env["WGL_SWAP_INTERVAL"] = "0"
        else:
            env.pop("WGL_SWAP_INTERVAL", None)
        # A strict GPU profile cannot turn the explicit recovery pair back into a GPU ICD.
        env["PS4_GL_REQUIRE_GPU"] = "1"
        env["PS4_GL_FPS"] = "40" if mode == "direct" else "9x"
        subprocess.run([str(Path(temp) / "test-gl.exe"), mode], cwd=temp, check=True, timeout=20, env=env)
