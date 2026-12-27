"""Build and test the optional x64 CPU-only OpenGL package in an isolated directory."""
from hashlib import sha256
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
targets = root / 'build/gl7/out64/src/gallium/targets'
output = root / 'Liverpool-Software-OpenGL-x64-v0.9.0.zip'
files = {
    'opengl32.dll': targets/'libgl-gdi/opengl32.dll',
    'ps4gpu_gl.dll': targets/'wgl/ps4gpu_gl.dll',
    'SoftGL.exe': root/'build/SoftGL.exe',
    'README.txt': root/'native/compat.txt',
    'sources/gladius-gl.patch': root/'native/gladius-gl.patch',
    'sources/gl.cmd': root/'native/gl.cmd',
    'sources/ps4_frame_channel.h': root/'native/ps4_frame_channel.h',
    'sources/test-gl.cpp': root/'native/test-gl.cpp',
    'sources/SOURCES.md': root/'native/SOURCES.md',
}
for name in ('NOTICE', 'NOTICE.txt', 'LICENSE.md', 'THIRD-PARTY.md', 'licenses/Mesa-license.rst',
             'licenses/SOURCES.txt', 'licenses/amdgpu-wddm-THIRD-PARTY.md'):
    files[name] = root/'ps4gpu'/name
for name in ('test-gl.py', 'test-radv.py', 'test-radv.c', 'test-radv.cpp'):
    files['sources/'+name] = root/'native'/name
for path in (root/'ps4gpu/licenses/mesa').rglob('*'):
    if path.is_file():
        files[path.relative_to(root/'ps4gpu').as_posix()] = path
if files['ps4gpu_gl.dll'].read_bytes() != (root/'Gladius/9924/Render/ps4gpu_gl.dll').read_bytes():
    raise ValueError('Rebuild the matching Pro package first')

pending = output.with_suffix('.tmp')
with ZipFile(pending, 'w', ZIP_DEFLATED) as archive:
    manifest = []
    for name, path in sorted(files.items()):
        data = path.read_bytes()
        manifest.append(sha256(data).hexdigest() + '  ' + name + '\n')
        archive.writestr(name, data)
    archive.writestr('SHA256SUMS.txt', ''.join(manifest))
with TemporaryDirectory(dir=root/'build') as test, ZipFile(pending) as archive:
    archive.extractall(test)
    for line in archive.read('SHA256SUMS.txt').decode('ascii').splitlines():
        digest, name = line.split('  ', 1)
        if sha256((Path(test)/name).read_bytes()).hexdigest() != digest:
            raise ValueError(name)
    env = dict(os.environ)
    env.pop('WGL_SWAP_INTERVAL', None)
    for mode in ('direct','gdi'):
        subprocess.run([str(Path(test)/'SoftGL.exe'),mode],cwd=test,env=env,check=True,timeout=25)
pending.replace(output)
sumline = sha256(output.read_bytes()).hexdigest() + '  ' + output.name
output.with_suffix('.zip.sha256').write_text(sumline + '\n', encoding='ascii')
print(sumline)
