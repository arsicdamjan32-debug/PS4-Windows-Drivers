"""Check the Pro x64 driver kit and the hosted RADV interface without a GPU."""
from pathlib import Path
import ctypes as ct, hashlib, json, re, subprocess as sp, sys
root=Path(__file__).resolve().parents[1]
pro=root/'Gladius/9924/Render'
base=root/'ps4gpu'
text=(pro/'ps4gpu.inf').read_text()
assert set(re.findall(r'VEN_1002&DEV_(\w{4})',text))=={'9924'}
assert '1.1.0.6' in text and 'Ps4GpuStage, 0x00010001, 0' in text
assert not any(x in text for x in ('d3d12','Wow,','gl32.dll'))
assert 'DwmForceCpu, 0x00010001, 1' in text
files=text.split('[Ps4Gpu_Files]')[1].split('[')[0].strip().splitlines()
assert set(files)==set(re.findall(r'^([\w.]+) = 1$',text.split('[SourceDisksFiles]')[1].split('[Manufacturer]')[0],re.M))
assert len(files)==12 and all((pro/f).is_file() for f in files)
sp.run([sys.executable,root/'build/checkpe.py',pro/'ps4gpu.sys'],check=True,stdout=sp.DEVNULL)
assert (pro/'ps4gpu.sys').read_bytes()!=(base/'ps4gpu.sys').read_bytes()
assert json.loads((pro/'radeon_icd.x86_64.json').read_text())['ICD']['library_path']==r'.\vulkan_radeon.dll'
config=(pro/'amdgpu_wddm_d3d11.config').read_bytes()
assert config[:68]==(base/'amdgpu_wddm_d3d11.config').read_bytes()[:68]
assert config[68:]==b''.join(hashlib.sha256((pro/n).read_bytes()).digest() for n in ('amdgpu_wddm_dxvk.dll','amdgpu_wddm_radv_d3d11.dll'))
assert (pro/'amdgpu_wddm_radv_d3d11.dll').read_bytes()==(pro/'vulkan_radeon.dll').read_bytes()
assert (pro/'vulkan_radeon.dll').read_bytes()==(root/'build/mesa-pro/bin64/src/amd/vulkan/vulkan_radeon.dll').read_bytes()
assert r'OpenGLDriverName, 0x00010000, %13%\ps4gpu_gl.dll' in text
for folder,name,exports in [('wgl','ps4gpu_gl.dll',['DrvCreateContext','DrvSetPixelFormat','DrvSwapBuffers','DrvValidateVersion']),
                            ('d3d10umd','bc250d3d_radeonsi.dll',['WindowBridgePresentLinear','OpenAdapter10'])]:
    image=pro/name
    assert image.read_bytes()==(root/'build/gl7/out64/src/gallium/targets'/folder/name).read_bytes()
    assert image.read_bytes()!=(base/name).read_bytes()
    tool=root/'build/llvm-mingw-20261215-ucrt-x86_64/bin/llvm-readobj.exe'
    report=sp.check_output([tool,'--coff-exports','--coff-imports',image],text=True)
    assert 'COFF-x86-64' in report and all('Name: '+e+'\n' in report for e in exports),name
    assert not re.search('Name: (vcruntime|msvcp|ucrtbase|api-ms-win-crt)',report,re.I)
print('PASS Pro x64 OpenGL ICD, bridge exports and static runtime')
def contract(folder):
    lib=ct.WinDLL(str(folder/'amdgpu_wddm_radv_d3d11.dll'))
    get=lib.vk_icdGetInstanceProcAddr
    get.argtypes=[ct.c_void_p,ct.c_char_p]
    get.restype=ct.c_void_p
    addr=get(None,b'bc250GetHostContract')
    assert addr and get(None,b'vkCreateInstance')
    query=ct.WINFUNCTYPE(ct.c_int,ct.c_uint,ct.c_void_p)(addr)
    result=(ct.c_uint*17)()
    assert query(ct.sizeof(result),result)==0 and result[2]==8
    return list(result)
assert contract(pro)==contract(base)
print('PASS Pro WDDM package, kernel PE, DXVK and RADV hashes, x64 hosted renderer ABI')
