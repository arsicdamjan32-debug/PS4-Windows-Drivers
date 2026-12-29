"""Build Liverpool Setup with freshly built miniports and a pinned user-mode engine kit."""
from argparse import ArgumentParser
from hashlib import sha256
import os
import re
import runpy
from pathlib import Path
import subprocess as sp
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZIP_STORED

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / 'build'
SETUP = ROOT / 'setup'
KIT = 'Liverpool-v0.9.0-test.1.zip'
BASE_SHA = 'ba2e833fbc2efcb4b42ca832468c2d1d7329577c0a68a0f4a436a038d4c5f441'
NAME = 'Liverpool-Setup-v0.9.5-x64'


def digest(path):
    with open(path, 'rb') as stream:
        h = sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            h.update(block)
        return h.hexdigest()


VERSIONS = runpy.run_path(str(ROOT/'native/render.py'))
KERNELS = {
    'ps4gpu': ('9920', 'ps4gpu', 'family', VERSIONS['BASE_VERSION']),
    'Gladius/9924': ('9924', 'ps4dod', 'pro', VERSIONS['DOD_VERSION']),
    'Gladius/9924/Render': ('9924-render', 'ps4gpu', 'pro3d', VERSIONS['PRO_VERSION']),
}
# Keep graphics engines pinned independently. These three small application
# helpers implement the current source's P/Invoke ABI and must be rebuilt.
NATIVE_PANEL = {
    'Panel/LiverpoolGpu.dll': 0x8664,
    'Panel/Win32/LiverpoolGpu.dll': 0x14c,
    'Panel/Win32/Probe.exe': 0x14c,
}
PANEL_EXPORTS = {'Dx9Test', 'Dx12Test', 'DrawTest', 'PresentTest', 'DxInventory',
                 'VulkanTest', 'OpenMonitor', 'ReadDiagnostics'}


def catalog(data):
    result = {}
    for line in data.decode('ascii').splitlines():
        match = re.fullmatch(r'(992[0234]|9924-render) ([a-zA-Z0-9_][a-zA-Z0-9_.-]*) ([0-9a-f]{64})', line)
        if not match or (match[1], match[2]) in result:
            raise ValueError('Malformed or duplicate install entry: ' + line)
        result[(match[1], match[2])] = match[3]
    return result


def validate_changes(old, current):
    # All user-mode engine hashes and file names remain pinned to the release.
    # Only the new INF/SYS pairs may change, including each shared family row.
    if current.keys() != old.keys():
        raise ValueError('Driver catalog inventory changed')
    for key, value in current.items():
        if (old[key] != value) != key[1].endswith(('.inf','.sys')):
            raise ValueError('Wrong payload generation for ' + ' '.join(key))
    if len({current[device, service+'.sys'] for device, service, _, _ in KERNELS.values()}) != 3:
        raise ValueError('Each miniport requires a separate build')


def verify_kernel(device, service, version, inf, image):
    info = inf.decode('ascii')
    ids = set(re.findall(r'PCI\\VEN_1002&DEV_([0-9A-F]{4})', info))
    versions = re.findall(r'^DriverVer\s*=\s*\d{2}/\d{2}/\d{4},([0-9.]+)\s*$', info, re.M)
    if (ids != ({'9920','9922','9923'} if device=='9920' else {'9924'}) or versions != [version]
            or not re.search(r'^'+service+r'\.sys\s*=\s*1\s*$', info, re.M)):
        raise ValueError('Unexpected INF for '+device+' '+service+' '+version)
    if service=='ps4gpu' and 'Ps4GpuStage, 0x00010001, 0' not in info:
        raise ValueError('Stage 0 must remain the installation default')
    validate_machine(image, 0x8664, service, native=True)


def validate_machine(image, machine, name, native=False):
    pos = int.from_bytes(image[60:64], 'little')
    if (pos < 64 or len(image)<pos+96 or image[:2]!=b'MZ' or image[pos:pos+4]!=b'PE\0\0'
            or int.from_bytes(image[pos+4:pos+6], 'little') != machine
            or (native and image[pos+92:pos+94]!=b'\x01\x00')):
        raise ValueError('Unexpected Windows binary for ' + name)


def validate_native_panel(path, machine, name):
    image = path.read_bytes()
    validate_machine(image, machine, name)
    if name.endswith('.dll'):
        readobj = BUILD / 'llvm-mingw-20261215-ucrt-x86_64/bin/llvm-readobj.exe'
        report = sp.check_output([readobj, '--coff-exports', path], text=True, timeout=30)
        exports = set(re.findall(r'^\s*Name: (\S+)\s*$', report, re.M))
        if not PANEL_EXPORTS <= exports:
            raise ValueError('Rebuild the current native panel exports for '+name)
        if path.read_bytes() != image:
            raise ValueError('Native panel file changed during validation: '+name)
    elif any(option.encode('utf-16le') not in image for option in ('--probe-dx9', '--probe-dx9-host')):
        raise ValueError('Rebuild the current x86 probe dispatch for '+name)
    return image


def build_native_panel():
    # Build.cmd compiles both native bitnesses and the managed x86 dispatcher.
    # A failed rebuild stops packaging before any old helper can be reused.
    sp.run(['cmd.exe', '/d', '/c', 'Build.cmd'], cwd=ROOT, check=True)


def local_files(old, current):
    validate_changes(old, current)
    files = {}
    for folder, (device, service, obj, version) in KERNELS.items():
        inf, sys = (folder+'/'+service+ext for ext in ('.inf','.sys'))
        for name in (inf, sys):
            data = (ROOT / name).read_bytes()
            if current[device, Path(name).name] != sha256(data).hexdigest():
                raise ValueError('Rebuild the installation catalog for '+name)
            files[name] = data
        verify_kernel(device, service, version, files[inf], files[sys])
        if (BUILD / obj / (service+'.sys')).read_bytes() != files[sys]:
            raise ValueError('Driver differs from the build output for '+folder)
    stage_script = 'ps4gpu/set-stage.ps1'
    script = (ROOT / stage_script).read_bytes()
    if sha256(script).hexdigest().upper() not in (ROOT / 'src/Driver.cs').read_text(encoding='utf-8-sig'):
        raise ValueError('Update the stage script pin in Driver.cs')
    files[stage_script] = script
    stage_cmd = 'ps4gpu/set-stage.cmd'
    command = (ROOT/stage_cmd).read_bytes()
    if sha256(command).hexdigest().upper() not in (ROOT/'src/Driver.cs').read_text(encoding='utf-8-sig'):
        raise ValueError('Update the stage launcher pin in Driver.cs')
    files[stage_cmd] = command
    for name, machine in NATIVE_PANEL.items():
        files[name] = validate_native_panel(ROOT/name, machine, name)
    return files


def stage(kit, out):
    # Verify the complete pinned archive, then stage a closed set of replacements.
    if digest(kit) != BASE_SHA:
        raise ValueError('Expected the original GitHub release asset ' + KIT)
    current = catalog((ROOT/'src/payload.sha256').read_bytes())
    with ZipFile(kit) as archive:
        listing = archive.read('SHA256SUMS.txt').decode('ascii').splitlines()
        entries = {name: h for h, name in (line.split('  ', 1) for line in listing)}
        if (len(entries) != len(listing) or len(entries)+1 != len(archive.namelist())
                or set(entries) | {'SHA256SUMS.txt'} != set(archive.namelist())):
            raise ValueError('Unexpected archive manifest')
        replacements = local_files(catalog(archive.read('src/payload.sha256')), current)
        for name, expected in entries.items():
            data = archive.read(name)
            if sha256(data).hexdigest() != expected:
                raise ValueError(name)
            if name == 'src/Sign.ps1' and (ROOT / name).read_bytes() != data:
                raise ValueError('Source differs from the locked driver kit: ' + name)
            if name.startswith(('Panel/', 'ps4gpu/', 'Gladius/', 'SoftwareGL/')) and name != 'Panel/Liverpool.exe':
                target = out / name
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(replacements.pop(name, data))
        if replacements:
            raise ValueError('Missing base entries for ' + ', '.join(replacements))
    for (device, name), expected in current.items():
        folder = {'9924': 'Gladius/9924', '9924-render': 'Gladius/9924/Render'}.get(device, 'ps4gpu')
        if digest(out / folder / name) != expected:
            raise ValueError(device + ' ' + name)
    for name in ('THIRD-PARTY.md', 'ACCELERATION.md', 'PS4-PRO.md', 'ENGINEERING.md', 'INSTALL.md'):
        (out / name).write_bytes((ROOT / name).read_bytes())
    for name in ('native/collect-startup.ps1', 'native/collect-startup.cmd',
                 'docs/VALIDATION-0.9.5.md', 'docs/CHANGES-0.9.5.md'):
        target = out/name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes((ROOT/name).read_bytes())
    for name in ('uninstall.ps1', 'uninstall.cmd'):
        (out/'ps4gpu'/name).write_bytes((ROOT/'native'/name).read_bytes())


def compile_panel(work, out):
    csc = Path(os.environ['SystemRoot']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    common = [csc, '/nologo', '/optimize+', '/codepage:65001', '/platform:x64']
    sp.run([*common, '/out:' + str(work / 'Art.exe'), SETUP / 'Art.cs'], check=True)
    sp.run([work / 'Art.exe', work], check=True)
    assets = [('softgl.sha256', 'SoftwareGL', ['SoftGL.exe', 'opengl32.dll', 'ps4gpu_gl.dll']),
              ('probe32.sha256', 'Panel/Win32', ['Probe.exe', 'LiverpoolGpu.dll'])]
    for file, folder, names in assets:
        (work / file).write_bytes(''.join(digest(out / folder / name) + '  ' + name + '\n'
                                           for name in names).encode('ascii'))
    resources = [ROOT / 'src/payload.sha256', ROOT / 'src/Sign.ps1', work / 'softgl.sha256', work / 'probe32.sha256']
    sp.run([*common, '/target:winexe', '/reference:System.IO.Compression.dll',
            '/reference:System.Web.Extensions.dll', '/win32icon:' + str(work / 'app.ico'),
            '/out:' + str(out / 'Panel/Liverpool.exe'), *['/resource:' + str(p) + ',' + p.name for p in resources],
            *sorted((ROOT / 'src').glob('*.cs'))], check=True)


def build(args):
    compiler = args.iscc.resolve()
    if sp.check_output([compiler, '--version'], text=True).strip() != '7.1.1':
        raise ValueError('Use the tested Inno Setup 7.1.1 compiler')
    dist = args.out.resolve()
    dist.mkdir(parents=True, exist_ok=True)
    BUILD.mkdir(exist_ok=True)
    if digest(args.kit) != BASE_SHA:
        raise ValueError('Expected the original GitHub release asset ' + KIT)
    build_native_panel()
    with TemporaryDirectory(prefix='installer-', dir=BUILD) as temp:
        work = Path(temp)
        out = work / 'app'
        stage(args.kit, out)
        compile_panel(work, out)
        first = [Path('Panel/Liverpool.exe'), Path('Panel/LiverpoolGpu.dll')]
        files = first + sorted(p.relative_to(out) for p in out.rglob('*') if p.is_file() and p.relative_to(out) not in first)
        hashes = {p: digest(out / p) for p in files}
        # Keep the x64 probe files first for immediate extraction during detection.
        # Explicit entries also avoid including any unexpected file at compile time.
        manifest = ''.join(f'{h}  {p.as_posix()}\n' for p, h in hashes.items())
        (out / 'SHA256SUMS.txt').write_bytes(manifest.encode('ascii'))
        hashes[Path('SHA256SUMS.txt')] = digest(out / 'SHA256SUMS.txt')
        lines = []
        for p, h in hashes.items():
            dest = '{app}' if p.parent == Path('.') else '{app}\\' + str(p.parent)
            lines.append(f'Source: "{{#Work}}\\app\\{p}"; DestDir: "{dest}"; Flags: ignoreversion; '
                         f"AfterInstall: VerifyInstalled('{h}')")
        (work / 'files.iss').write_text('\n'.join(lines) + '\n', encoding='utf-8-sig')
        options = [compiler, '--no-ide-signtools', '--output-dir=' + str(dist), '--define=Work=' + str(work),
                   '--define=FileCount=' + str(len(hashes))]
        for smoke in ([True] if args.smoke_only else [True, False] if args.smoke else [False]):
            name = 'Smoke-Liverpool' if smoke else NAME
            extra = ['--define=Smoke', '--no-compression'] if smoke else []
            print('Building', name, len(hashes), 'verified files', flush=True)
            sp.run([*options, '--output-filename=' + name, *extra, SETUP / 'Liverpool.iss'], check=True)
            (dist / (name + '.manifest')).write_bytes(manifest.encode('ascii'))
            if smoke:
                continue
            exe = dist / (NAME + '.exe')
            bundle = dist / (NAME + '.zip')
            checksum = digest(exe) + '  ' + exe.name + '\n'
            with ZipFile(bundle, 'w', ZIP_STORED) as z:
                z.write(exe, exe.name)
                z.writestr('SHA256SUMS.txt', checksum)
                z.write(ROOT / 'INSTALL.md', 'INSTALL.md')
                z.write(ROOT / 'THIRD-PARTY.md', 'THIRD-PARTY.md')
            with ZipFile(bundle) as z:
                if z.testzip() or sha256(z.read(exe.name)).hexdigest() != digest(exe):
                    raise ValueError('Installer ZIP verification failed')
            checksum += digest(bundle) + '  ' + bundle.name + '\n'
            (dist / 'SHA256SUMS.txt').write_bytes(checksum.encode('ascii'))
            print(checksum, end='')


if __name__ == '__main__':
    cli = ArgumentParser(description=__doc__)
    cli.add_argument('--kit', type=Path, default=ROOT / KIT)
    cli.add_argument('--iscc', type=Path, default=BUILD / 'inno711/ISCC.exe')
    cli.add_argument('--out', type=Path, default=BUILD / 'setup95')
    cli.add_argument('--smoke', action='store_true', help='also build a private, non-admin test installer')
    cli.add_argument('--smoke-only', action='store_true', help='build only the private installer')
    build(cli.parse_args())
