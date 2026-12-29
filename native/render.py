"""PS4 Pro WDDM overlay and shared x64/WOW64 engines on the common Liverpool code, built in an isolated tree."""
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
         ('unexpected device, expected Fat or Slim','expected PS4 Pro 1002:9924'))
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


BASE_VERSION='1.0.15.0'
PRO_VERSION='1.1.0.10'
DOD_VERSION='1.0.0.13'


def digest(file):
    return sha256(file.read_bytes()).digest()


def engine_config(original,dxvk,old_radv,radv):
    # This is a binary, versioned shell contract. Only replace the RADV hash.
    if len(original)!=132 or original[68:]!=digest(dxvk)+digest(old_radv):
        raise ValueError('Unexpected DXVK engine manifest for '+dxvk.name)
    return original[:100]+digest(radv)


def package_engines(root,out):
    stock=root.parent/'PS4-Windows-Drivers/ps4gpu'
    mesa=root/'build/mesa-pro'
    icd=json.loads((mesa/'bin64/src/amd/vulkan/radeon_icd.x86_64.json').read_text())['ICD']
    for bits,suffix in (('64',''),('32','32')):
        targets=root/('build/gl7/out'+bits+'/src/gallium/targets')
        radv=mesa/('bin'+bits+'/src/amd/vulkan/vulkan_radeon.dll')
        vk='vulkan_radeon'+suffix+'.dll'
        hosted='amdgpu_wddm_radv_d3d11'+suffix+'.dll'
        dxvk='amdgpu_wddm_dxvk'+suffix+'.dll'
        config='amdgpu_wddm_d3d11'+suffix+'.config'
        manifest='radeon_icd'+(suffix or '.x86_64')+'.json'
        spec=json.loads((stock/manifest).read_text())
        if spec['ICD']['library_path']!='.\\'+vk or spec['ICD']['library_arch']!=bits:
            raise ValueError('Unexpected ICD path or bitness in '+manifest)
        spec['ICD']['api_version']=icd['api_version']
        encoded=engine_config((stock/config).read_bytes(),out/dxvk,stock/hosted,radv)
        shutil.copy2(radv,out/vk)
        shutil.copy2(radv,out/hosted)
        if bits=='64':
            # The D3D12 shell uses its own copy. There is no x86 OpenAdapter12.
            shutil.copy2(radv,out/'amdgpu_wddm_radv_d3d12.dll')
        for folder,name in [('wgl','ps4gpu_gl'),('d3d10umd','bc250d3d_radeonsi')]:
            file=name+suffix+'.dll'
            shutil.copy2(targets/folder/file,out/file)
        (out/config).write_bytes(encoded)
        (out/manifest).write_text(json.dumps(spec,indent=4)+'\n',encoding='ascii')


def package(root,out):
    base=root/'ps4gpu'
    spec=(base/'ps4gpu.inf').read_text()
    # Refuse a stale base build. The UMDs validate device identity and topology
    # for both families. Keep the Pro desktop on the conservative DWM route.
    if spec.count(','+BASE_VERSION+'\n')!=1:
        raise ValueError('Build the matching Fat/Slim driver before packaging Pro')
    lines=[]
    for s in spec.splitlines():
        if s.startswith((';','Name9920','Name9922','%Name9920','%Name9922')): continue
        if s.startswith('HKLM,') and ', Allow,' in s: continue
        if s.startswith(('Name9923','%Name9923')):
            s=s.replace('9923','9924').replace('Liverpool Slim CUH-2xxx','Gladius Pro CUH-7xxx (3D test)')
        s=s.replace(','+BASE_VERSION,','+PRO_VERSION).replace('DwmForceCpu, 0x00010001, 0','DwmForceCpu, 0x00010001, 1')
        lines.append(s)
    files=re.findall(r'^([\w.]+)\s*=',spec.split('[SourceDisksFiles]')[1].split('[Manufacturer]')[0],re.M)
    if len(set(files))!=24 or len(files)!=24 or files[0]!='ps4gpu.sys':
        raise ValueError('Unexpected render payload')
    for f in files[1:]:
        shutil.copy2(base/f,out/f)
    # Always use the separately compiled Pro miniport, never the base SYS.
    (out/'ps4gpu.inf').write_bytes(('\r\n'.join(lines)+'\r\n').encode('ascii'))
