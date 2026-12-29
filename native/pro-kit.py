"""Build the PS4 Pro-only distribution from the verified v0.9.5 driver binaries."""
from hashlib import sha256
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
source = Path(sys.argv[1]) if len(sys.argv) > 1 else root / 'Liverpool-v0.9.5-test.1.zip'
output = root / 'Liverpool-PS4-Pro-ONLY-v0.9.5-pro.1.zip'



def pro_stage(script):
    anchor = b'    $gpu = $found[0]\r\n'
    guard = rb"    if ($gpu.InstanceId -notmatch '^PCI\\VEN_1002&DEV_9924(?:&|\\|$)') { throw 'PS4 Pro only (1002:9924).' }"
    if script.count(anchor) != 1:
        raise ValueError('Unexpected stage script')
    return script.replace(anchor, anchor + guard + b'\r\n')


def package():
    files = {}
    with ZipFile(source) as base:
        manifest = (root/'src/payload.sha256').read_bytes()
        if base.read('src/payload.sha256') != manifest:
            raise ValueError('The ZIP does not match the local installation catalog')
        for name in ('Panel/LiverpoolGpu.dll', 'ps4gpu/set-stage.cmd', 'ps4gpu/set-stage.ps1'):
            if base.read(name) != (root/name).read_bytes():
                raise ValueError('Rebuild the matching kit before packaging ' + name)
        for name in base.namelist():
            if name.startswith(('ps4gpu/licenses/', 'Panel/Vulkan/', 'Panel/Win32/', 'SoftwareGL/')) or name in (
                'Panel/LiverpoolGpu.dll', 'ps4gpu/set-stage.cmd', 'THIRD-PARTY.md',
                'native/SOURCES.md', 'native/ps4_frame_channel.h', 'native/gladius-gl.patch', 'native/gladius-radv.patch',
                'native/collect-startup.ps1', 'native/collect-startup.cmd',
                'ps4gpu/uninstall.cmd', 'ps4gpu/uninstall.ps1',
                'ps4gpu/NOTICE.txt', 'ps4gpu/NOTICE', 'ps4gpu/LICENSE.md', 'ps4gpu/THIRD-PARTY.md'):
                files[name] = base.read(name)
        files['ps4gpu/set-stage.ps1'] = pro_stage(base.read('ps4gpu/set-stage.ps1'))
        lines = []
        for line in manifest.splitlines():
            device, name, digest = line.decode('ascii').split()
            if device not in ('9924', '9924-render'):
                continue
            folder = 'Gladius/9924/' + ('Render/' if device == '9924-render' else '')
            data = base.read(folder + name)
            if sha256(data).hexdigest() != digest:
                raise ValueError(name)
            if name.endswith('.inf') and set(re.findall(rb'VEN_1002&DEV_(\w{4})', data)) != {b'9924'}:
                raise ValueError('Unexpected target in ' + name)
            files[folder + name] = data
            lines.append(line)
    if len(lines) != 27 or len([n for n in files if n.endswith('.inf')]) != 2:
        raise ValueError('Incomplete PS4 Pro package')
    files['Panel/Compact.exe'] = (root / 'build/CompactPro.exe').read_bytes()
    files['README.md'] = (root / 'PS4-PRO.md').read_bytes()
    for name in ('INSTALL.md', 'ACCELERATION.md', 'PS4-PRO.md',
                 'docs/VALIDATION-0.9.5.md', 'docs/CHANGES-0.9.5.md'):
        files[name] = (root / name).read_bytes()
    csc = Path(os.environ['SystemRoot']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    with TemporaryDirectory() as tmp:
        manifest = Path(tmp) / 'payload.sha256'
        manifest.write_bytes(b'\r\n'.join(lines) + b'\r\n')
        panel = Path(tmp) / 'Liverpool.exe'
        subprocess.run([csc, '/nologo', '/target:winexe', '/platform:x64', '/define:PRO_ONLY',
                        '/resource:' + str(manifest) + ',payload.sha256', '/resource:src/Sign.ps1,Sign.ps1',
                        '/resource:build/softgl.sha256,softgl.sha256', '/resource:build/probe32.sha256,probe32.sha256',
                        '/optimize+', '/codepage:65001', '/out:' + str(panel), '/reference:System.IO.Compression.dll',
                        '/reference:System.Web.Extensions.dll', *sorted((root / 'src').glob('*.cs'))], cwd=root, check=True)
        files['Panel/Liverpool.exe'] = panel.read_bytes()
    files['SHA256SUMS.txt'] = ''.join(sha256(data).hexdigest() + '  ' + name + '\n'
                                       for name, data in sorted(files.items())).encode('ascii')
    temp = output.with_suffix('.tmp')
    with ZipFile(temp, 'w', ZIP_DEFLATED) as archive:
        for name, data in sorted(files.items()):
            archive.writestr(name, data)
    with ZipFile(temp) as archive:
        for name, data in files.items():
            if archive.read(name) != data:
                raise ValueError(name)
    temp.replace(output)
    print(sha256(output.read_bytes()).hexdigest(), output)


if __name__ == '__main__':
    package()
