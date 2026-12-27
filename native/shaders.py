"""Rebuild embedded D3D and Vulkan shader bytecode. No compiler DLL needed on the console."""
from pathlib import Path
import os, struct, subprocess, tempfile
root=Path(__file__).resolve().parents[1]
fxc=Path(os.environ['ProgramFiles(x86)'])/'Windows Kits/10/bin/10.0.22621.0/x64/fxc.exe'
header='// Generated from native/pattern.hlsl by native/shaders.py (SDK 22621).\n#pragma once\n'
with tempfile.TemporaryDirectory() as work:
    obj=Path(work)/'test.dxbc'
    for entry in ('vs','ps','tiles','inverse'):
        subprocess.run([fxc,'/nologo','/T','vs_5_0' if entry=='vs' else 'ps_5_0','/E',entry,'/Qstrip_reflect',
                        '/Qstrip_debug','/O3','/WX','/Fo',obj,root/'native/pattern.hlsl'],check=True)
        code=obj.read_bytes()
        if code[:4]!=b'DXBC' or len(code)>16384:raise ValueError(entry)
        header+='alignas(4) static constexpr unsigned char pattern_'+entry+'[]={\n'
        for n in range(0,len(code),16):
            header+='    '+''.join('0x%02x,'%v for v in code[n:n+16])+'\n'
        header+='};\n'
(root/'src/PatternShaders.h').write_text(header,encoding='ascii',newline='\n')

validator=Path(os.environ.get('GLSLANG_VALIDATOR',root/'build/mesa-pro/tools/Scripts/glslangValidator.exe'))
header='// Generated from native/pattern.vert and .frag by native/shaders.py.\n#pragma once\n'
with tempfile.TemporaryDirectory() as work:
    obj=Path(work)/'test.spv'
    for stage in ('vert','frag'):
        subprocess.run([validator,'-V','--target-env','vulkan1.0','-o',obj,root/('native/pattern.'+stage)],check=True)
        code=obj.read_bytes()
        if len(code)%4 or not 20<=len(code)<=16384:raise ValueError(stage)
        words=struct.unpack('<%dI'%(len(code)//4),code)
        if words[:2]!=(0x07230203,0x00010000):raise ValueError(stage)
        header+='static constexpr uint32_t spirv_'+stage+'[]={\n'
        for n in range(0,len(words),8):
            header+='    '+''.join('0x%08xu,'%v for v in words[n:n+8])+'\n'
        header+='};\n'
(root/'src/PatternSpirv.h').write_text(header,encoding='ascii',newline='\n')
