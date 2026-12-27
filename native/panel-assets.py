"""Stage private test runtimes. Never write to a Windows or game directory."""
from hashlib import sha256
from pathlib import Path
import re
import shutil

root = Path(__file__).resolve().parents[1]
build = root/'build'
mesa = build/'gl7/out64/src/gallium/targets'
loader = build/'loader/panel'
soft = root/'SoftwareGL'
private = root/'Panel/Vulkan'
files = {'SoftGL.exe': build/'SoftGL.exe', 'opengl32.dll': mesa/'libgl-gdi/opengl32.dll',
         'ps4gpu_gl.dll': mesa/'wgl/ps4gpu_gl.dll'}


def prepare():
    pin = bytes(int(s,16) for s in re.findall(r'0x([0-9a-f]{2})', (root/'native/loader_hash.h').read_text()))
    if ('const string sha="'+pin.hex().upper()+'"') not in (root/'src/Library.cs').read_text(encoding='utf-8'):
        raise ValueError('The game and diagnostic probes must pin the same Vulkan loader')
    if pin != sha256((loader/'vulkan-1.dll').read_bytes()).digest():
        raise ValueError('Rebuild the pinned loader with native/loader.cmd')
    if files['ps4gpu_gl.dll'].read_bytes() != (root/'Gladius/9924/Render/ps4gpu_gl.dll').read_bytes():
        raise ValueError('Mismatched Pro and software OpenGL builds')
    private.mkdir(parents=True,exist_ok=True)
    soft.mkdir(exist_ok=True)
    for name in ['vulkan-1.dll','NOTICE.txt']:
        shutil.copyfile(loader/name,private/name)
    catalog = []
    for name,source in files.items():
        shutil.copyfile(source,soft/name)
        catalog.append(sha256((soft/name).read_bytes()).hexdigest()+'  '+name+'\n')
    (build/'softgl.sha256').write_bytes(''.join(catalog).encode('ascii'))
    print('Staged private Vulkan loader and x64 CPU OpenGL test')


if __name__ == '__main__':
    prepare()
