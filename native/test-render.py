"""Check the exact x64 and WOW64 render kits without driver installation."""
from pathlib import Path
from hashlib import sha256
import json, re, runpy, subprocess as sp, sys

root=Path(__file__).resolve().parents[1]
pro=root/'Gladius/9924/Render'
base=root/'ps4gpu'
stock=root.parent/'PS4-Windows-Drivers/ps4gpu'
render=runpy.run_path(str(root/'native/render.py'))
readobj=root/'build/llvm-mingw-20261215-ucrt-x86_64/bin/llvm-readobj.exe'


def digest(file):
    return sha256(file.read_bytes()).digest()


def contract(folder,bits):
    suffix='32' if bits=='32' else ''
    icd='vulkan_radeon'+suffix+'.dll'
    hosted='amdgpu_wddm_radv_d3d11'+suffix+'.dll'
    dxvk='amdgpu_wddm_dxvk'+suffix+'.dll'
    gl='ps4gpu_gl'+suffix+'.dll'
    bridge='bc250d3d_radeonsi'+suffix+'.dll'
    name='amdgpu_wddm_d3d11'+suffix+'.config'
    config=(folder/name).read_bytes()
    assert config[:68]==(stock/name).read_bytes()[:68]
    assert config[68:]==digest(folder/dxvk)+digest(folder/hosted)
    original=(stock/name).read_bytes()
    for bad in (original[:-1],original+b'X',original[:68]+bytes(64)):
        try: render['engine_config'](bad,folder/dxvk,stock/hosted,folder/icd)
        except ValueError: pass
        else: raise ValueError('Invalid engine manifest accepted')
    spec=json.loads((folder/('radeon_icd'+(suffix or '.x86_64')+'.json')).read_text())['ICD']
    assert spec['library_path']=='.\\'+icd and spec['library_arch']==bits
    compiled=root/('build/mesa-pro/bin'+bits+'/src/amd/vulkan/vulkan_radeon.dll')
    assert digest(folder/icd)==digest(folder/hosted)==digest(compiled)
    for binary in [folder/gl,folder/icd]:
        assert 'PS4_PRESENT_CHANNEL'.encode('utf-16le') in binary.read_bytes(), binary
    for checkout in ['gl7','mesa-pro']:
        assert digest(root/'native/ps4_frame_channel.h')==digest(root/'build'/checkout/'mesa/src/util/ps4_frame_channel.h')
    for target,file,exports in [('wgl',gl,['DrvCreateContext','DrvSetPixelFormat','DrvSwapBuffers','DrvValidateVersion']),
                                ('d3d10umd',bridge,['WindowBridgePresentLinear','OpenAdapter10'])]:
        image=folder/file
        assert digest(image)==digest(root/('build/gl7/out'+bits+'/src/gallium/targets')/target/file)
        report=sp.check_output([readobj,'--coff-exports','--coff-imports',image],text=True)
        assert ('COFF-x86-64' if bits=='64' else 'COFF-i386') in report,file
        assert all('Name: '+e+'\n' in report for e in exports),file
        assert not re.search('Name: (vcruntime|msvcp|ucrtbase|api-ms-win-crt)',report,re.I)
    exe=root/('build/test-umd'+bits+'.exe')
    engines=[stock/hosted,folder/icd,folder/hosted]
    if bits=='64':
        d12=folder/'amdgpu_wddm_radv_d3d12.dll'
        assert digest(d12)==digest(compiled)
        engines.append(d12)
        sp.run([exe,'vkd3d',folder/'amdgpu_wddm_vkd3d.dll',folder/'amdgpu_wddm_d3d12.dll'],check=True,timeout=20)
    sp.run([exe,'vulkan',*engines],check=True,timeout=25)
    sp.run([exe,'gl',folder/gl,folder/bridge],check=True,timeout=20)
    sp.run([exe,'dxvk',folder/dxvk],check=True,timeout=20)


for folder in (base,pro):
    info=(folder/'ps4gpu.inf').read_text()
    ids={'9924'} if folder==pro else {'9920','9922','9923'}
    assert set(re.findall(r'VEN_1002&DEV_(\w{4})',info))==ids
    version=render['PRO_VERSION' if folder==pro else 'BASE_VERSION']
    assert ','+version+'\n' in info and 'Ps4GpuStage, 0x00010001, 0' in info
    assert 'DwmForceCpu, 0x00010001, '+('1' if folder==pro else '0') in info
    files=info.split('[Ps4Gpu_Files]')[1].split('[')[0].split(';')[0].strip().splitlines()
    assert len(files)==len(set(files))==24 and all((folder/f).is_file() for f in files)
    assert set(files)==set(re.findall(r'^([\w.]+) = 1$',info.split('[SourceDisksFiles]')[1].split('[Manufacturer]')[0],re.M))
    names=dict(re.findall(r'^HKR,, (\w+), 0x00010000, (.*)$',info,re.M))
    for suffix,wow in (('',''),('32','Wow')):
        route='bc250d3d_router'+suffix+'.dll'
        expected=['amdgpu_wddm_d3d11'+suffix+'.dll',route,route]
        if not wow: expected+=['amdgpu_wddm_d3d12.dll']
        for key,values in [('UserModeDriverName',expected),('OpenGLDriverName',['ps4gpu_gl'+suffix+'.dll']),
                           ('VulkanDriverName',['radeon_icd'+(suffix or '.x86_64')+'.json'])]:
            assert names[key+wow]==', '.join('%13%\\'+v for v in values) and set(values)<=set(files)
    sp.run([sys.executable,root/'build/checkpe.py',folder/'ps4gpu.sys'],check=True,stdout=sp.DEVNULL)
    for bits in ('64','32'): contract(folder,bits)
    print('PASS',version,'kernel PE, model restrictions, manifest, hosted engines, GL, Vulkan, D3D9/11/12 registrations')
for f in files:
    assert (digest(base/f)==digest(pro/f))==(f!='ps4gpu.sys'),f
assert ','+render['DOD_VERSION']+'\n' in (pro.parent/'ps4dod.inf').read_text()
