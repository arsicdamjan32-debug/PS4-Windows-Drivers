"""Rebuild embedded D3D shader bytecode. No compiler DLL needed on the console."""
from pathlib import Path
import os, subprocess, tempfile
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
