"""PS4 Pro x64 WDDM overlay on the common Liverpool code, built in an isolated tree."""
from pathlib import Path
from difflib import unified_diff
from hashlib import sha256
import json, re, shutil


def generate(root, src, folder):
    kmd=src/'driver/kmd'
    changes=[]
    def edit(name,*pairs):
        path=kmd/name
        variant=folder/name
        original=code=(variant if variant.exists() else path).read_text()
        for a,b in pairs:
            if code.count(a)!=1: raise ValueError((name,a))
            code=code.replace(a,b)
        changes.extend(unified_diff(original.splitlines(True),code.splitlines(True),'a/driver/kmd/'+name,'b/driver/kmd/'+name))
        (variant if variant.exists() else path).write_text(code,newline='\n')

    # Every object must use the same LVP_HW layout, including the ring and reset paths.
    edit('liverpool_regs.h',('LVP_MAX_SHADER_ENGINES                          2','LVP_MAX_SHADER_ENGINES                          4'),
         ('LVP_RASTER_CONFIG_1                             0x00000000u','LVP_RASTER_CONFIG_1                             0x0000002Eu'))
    edit('liverpool.c',('!Ps4Liverpool(Device->PciId)','Device->PciId != 0x99241002u'),
         ('unexpected device, expected Fat or Slim','expected PS4 Pro 1002:9924'),
         ('    LiverpoolStageRun(Device, bar, barBytes, message);','''    // Never start a Pro engine on a guessed framebuffer or line interrupt.
    if (message && scanout.Width && Ps4CompatiblePost(Device->Post.PhysicAddress.QuadPart,
        Device->Post.Width, Device->Post.Height, Device->Post.Pitch, scanout.Pitch)) {
        LiverpoolStageRun(Device, bar, barBytes, message);
    } else if (Device->LiverpoolHw && ((LVP_HW*)Device->LiverpoolHw)->Level) {
        Ps4RecordEngine(Device,1,STATUS_DEVICE_CONFIGURATION_ERROR);
        if (LiverpoolFullTable()) { status = STATUS_DEVICE_CONFIGURATION_ERROR; goto failed; }
    } else if (LiverpoolFullTable()) {
        status = STATUS_DEVICE_CONFIGURATION_ERROR;
        goto failed;
    }'''))
    edit('liverpool_ucode.c',('!Ps4Liverpool(Hw->Device->PciId)','Hw->Device->PciId != 0x99241002u'))
    edit('liverpool_constants.c',('2 SE, 1 SH','4 SE, 1 SH'),('256 B, 2 SE.', '256 B, 4 SE.'),
         ('0x12011003u','0x12012003u'),
         ('    if (rbPipes == 2 * LVP_MAX_SHADER_ENGINES) {','''    // Reject harvested RBs and unrecognized CU layouts before configuring the CP.
    if (!Ps4ProTopology(Hw->Gb.RbMask,Hw->Gb.CuMask)) {
        GuardLog("gladius: unsupported RB or CU topology");
        return STATUS_DEVICE_CONFIGURATION_ERROR;
    }
    if (rbPipes == 2 * LVP_MAX_SHADER_ENGINES) {'''),
         ('#include "liverpool_hw.h"','#include "liverpool_hw.h"\n#include "ps4_model.h"'),
         ('%lu of 4 render','%lu of 8 render'),
         ('    Hw->Gb.Valid = TRUE;', '''    if (Hw->Gb.RasterConfig != LVP_RASTER_CONFIG ||
        LvpRead(Hw,LVP_mmPA_SC_RASTER_CONFIG_1) != LVP_RASTER_CONFIG_1)
        return STATUS_DEVICE_HARDWARE_ERROR;
    Hw->Gb.Valid = TRUE;'''))
    edit('liverpool_caps.c',('!Ps4Liverpool(Device->PciId)','Device->PciId != 0x99241002u'),
         ('d->max_engine_clock = 800000;', 'd->max_engine_clock = 911000;'),
         ('1375000;              // kHz: GDDR5 at 5.5 Gbps','1700000;              // kHz: nominal GDDR5 at 6.8 Gbps'),
         ('d->num_tcc_blocks = 4;', 'd->num_tcc_blocks = 8;'),
         ('''    d->num_cu_per_sh = Popcount(hw->Gb.CuMask[0]) > Popcount(hw->Gb.CuMask[1]) ? Popcount(hw->Gb.CuMask[0])
                                                                               : Popcount(hw->Gb.CuMask[1]);''',
          '    d->num_cu_per_sh = 9;  // Checked on all four engines by Ps4ProTopology.'))
    (root/'native/gladius3d.patch').write_text(''.join(changes),newline='\n')


def package(root,out):
    base=root/'ps4gpu'
    radv=root/'build/mesa-pro/bin64/src/amd/vulkan'
    spec=(base/'ps4gpu.inf').read_text()
    # Only register the x64 ICD built with the Pro topology checks. Keep DWM on the CPU.
    files=['ps4gpu.sys','ps4gpuumd.dll','bc250d3d_router.dll','bc250d3d.dll','amdgpu_wddm_d3d11.dll',
           'amdgpu_wddm_dxvk.dll','amdgpu_wddm_radv_d3d11.dll','amdgpu_wddm_d3d11.config',
           'vulkan_radeon.dll','radeon_icd.x86_64.json','ps4gpu_gl.dll','bc250d3d_radeonsi.dll']
    targets=root/'build/gl7/out64/src/gallium/targets'
    gl={'ps4gpu_gl.dll':targets/'wgl/ps4gpu_gl.dll','bc250d3d_radeonsi.dll':targets/'d3d10umd/bc250d3d_radeonsi.dll'}
    lines=[]
    for s in spec.splitlines():
        if s.startswith(';') or s.startswith(('Name9920','Name9922','%Name9920','%Name9922')): continue
        if s.startswith('HKR,, ') and 'Wow,' in s: continue
        if re.match(r'^[\w.]+\.(dll|sys|config|json)\b',s) and s.split()[0] not in files:continue
        s=s.replace('9923','9924').replace('Liverpool Slim CUH-2xxx','Gladius Pro CUH-7xxx (3D test)')
        s=s.replace('1.0.10.0','1.1.0.4').replace('DwmForceCpu, 0x00010001, 0','DwmForceCpu, 0x00010001, 1')
        s=s.replace(r', %13%\amdgpu_wddm_d3d12.dll','')
        if s.startswith('HKLM,') and ', Allow,' in s:continue
        lines.append(s)
    (out/'ps4gpu.inf').write_bytes(('\r\n'.join(lines)+'\r\n').encode('ascii'))
    for f in files[1:]:
        if f in ('vulkan_radeon.dll','amdgpu_wddm_radv_d3d11.dll'):
            shutil.copy2(radv/'vulkan_radeon.dll',out/f)
        elif f in gl:shutil.copy2(gl[f],out/f)
        elif f.endswith('.json'):
            manifest=json.loads((radv/f).read_text())
            manifest['ICD']['library_path']=r'.\vulkan_radeon.dll'
            (out/f).write_text(json.dumps(manifest,indent=4))
        elif f.endswith('.config'):
            cfg=(base/f).read_bytes()
            def digest(name):return sha256((base/name).read_bytes()).digest()
            if len(cfg)!=132 or cfg[68:]!=digest(files[5])+digest(files[6]):raise ValueError('Unexpected DXVK engine manifest')
            (out/f).write_bytes(cfg[:100]+sha256((out/files[6]).read_bytes()).digest())
        else:shutil.copy2(base/f,out/f)
