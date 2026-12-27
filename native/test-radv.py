"""Exercise the same Mesa translation units and flags used in the driver build."""
import ctypes as ct
import json
from pathlib import Path
import subprocess as sp
import sys

commands = json.loads(Path('compile_commands.json').read_text())
archives = sorted(map(str, Path('.').rglob('*.a')))
system = ['synchronization.lib', 'kernel32.lib', 'advapi32.lib', 'user32.lib',
          'shell32.lib', 'ole32.lib', 'gdi32.lib', 'bcrypt.lib', 'ws2_32.lib']


def exercise(unit, source, output, wsi=False):
    entry = next(x for x in commands if x['file'].endswith(unit))
    args = entry['command'].split('"/Fd')[0].replace('"/showIncludes"', '')
    obj = output + '.obj'
    exe = output + '.exe'
    sp.run(args + f' /c /Fo{obj} ../../../native/{source}', check=True)
    # WSI tests include the C++ translation unit to access its private helpers.
    extra = ['dwmapi.lib'] if wsi else [entry['output']]
    sp.run(['lld-link', '/nologo', '/out:' + exe, '/opt:ref', obj,
            *extra, *archives, *system], check=True)
    sp.run(['./' + exe], check=True)


def standalone_icd():
    # Test the built DLL explicitly without registering it on the build PC.
    # Using VK_DRIVER_FILES can silently exercise a different installed driver.
    ptr, uint = ct.c_void_p, ct.c_uint
    icd = ct.WinDLL(str(Path('src/amd/vulkan/vulkan_radeon.dll').resolve()))
    get = icd.vk_icdGetInstanceProcAddr
    get.argtypes = [ptr, ct.c_char_p]
    get.restype = ptr
    version = uint(7)
    status = icd.vk_icdNegotiateLoaderICDInterfaceVersion(ct.byref(version))
    if status or version.value != 7 or not get(None, b'bc250GetHostContract'):
        raise RuntimeError('Missing loader interface v7 or DXVK host contract')

    class InstanceInfo(ct.Structure):
        _fields_ = [('sType', uint), ('pNext', ptr), ('flags', uint), ('application', ptr),
                    ('layers', uint), ('layerNames', ptr), ('extensions', uint),
                    ('extensionNames', ct.POINTER(ct.c_char_p))]

    extensions = (ct.c_char_p * 2)(b'VK_KHR_surface', b'VK_KHR_win32_surface')
    info = InstanceInfo(1, None, 0, None, 0, None, 2, extensions)
    instance = ptr()
    create = ct.WINFUNCTYPE(ct.c_int, ptr, ptr, ptr)(get(None, b'vkCreateInstance'))
    status = create(ct.byref(info), None, ct.byref(instance))
    if status or not instance.value:
        raise RuntimeError(f'Win32 vkCreateInstance failed with {status}')
    destroy = ct.WINFUNCTYPE(None, ptr, ptr)(get(instance, b'vkDestroyInstance'))
    try:
        for name in (b'vk_icdEnumerateAdapterPhysicalDevices', b'vkCreateWin32SurfaceKHR',
                     b'vkGetPhysicalDeviceWin32PresentationSupportKHR', b'vkCreateDevice',
                     b'vkGetDeviceProcAddr'):
            if not get(instance, name):
                raise RuntimeError(f'Missing ICD entry point {name}')
    finally:
        destroy(instance, None)
    print('PASS standalone RADV ICD v7, Win32 instance and DXVK host contract entry point')


exercise('radv_wddm2_caps.c', 'test-radv.c', 'test-radv')
# The GL checkout shares the caps harness but does not build Vulkan WSI.
if '--wsi' in sys.argv:
    exercise('wsi_common_win32.cpp', 'test-radv.cpp', 'test-wsi', wsi=True)
    if '--wow' not in sys.argv:
        standalone_icd()

if '--wow' in sys.argv:
    # A 64-bit build host cannot map a 32-bit DLL via ctypes. Invoke a real
    # 32-bit client so calling conventions and exports are checked as well.
    tester = Path('../../test-umd32.exe').resolve()
    if '--wsi' in sys.argv:
        args = ['vulkan', 'src/amd/vulkan/vulkan_radeon.dll',
                '../../../../PS4-Windows-Drivers/ps4gpu/amdgpu_wddm_radv_d3d1132.dll']
    else:
        args = ['gl', 'src/gallium/targets/wgl/ps4gpu_gl32.dll',
                'src/gallium/targets/d3d10umd/bc250d3d_radeonsi32.dll']
    sp.run([tester, *args], check=True, timeout=30)
