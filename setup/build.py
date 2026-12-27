"""Rebuild Liverpool Setup from source plus the pinned v0.9.0 native payload."""
from argparse import ArgumentParser
from hashlib import sha256
import os
from pathlib import Path
import subprocess as sp
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZIP_STORED

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / 'build'
SETUP = ROOT / 'setup'
KIT = 'Liverpool-v0.9.0-test.1.zip'
BASE_SHA = 'ba2e833fbc2efcb4b42ca832468c2d1d7329577c0a68a0f4a436a038d4c5f441'
NAME = 'Liverpool-Setup-v0.9.1-x64'


def digest(path):
    with open(path, 'rb') as stream:
        h = sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            h.update(block)
        return h.hexdigest()


def stage(kit, out):
    # Native dependencies are intentionally unchanged in this panel release.
    # Never package arbitrary working copies, signing material, logs or saves.
    if digest(kit) != BASE_SHA:
        raise ValueError('Expected the original GitHub release asset ' + KIT)
    with ZipFile(kit) as archive:
        listing = archive.read('SHA256SUMS.txt').decode('ascii').splitlines()
        entries = {name: h for h, name in (line.split('  ', 1) for line in listing)}
        if len(entries) != len(listing) or set(entries) | {'SHA256SUMS.txt'} != set(archive.namelist()):
            raise ValueError('Unexpected archive manifest')
        for name, expected in entries.items():
            data = archive.read(name)
            if sha256(data).hexdigest() != expected:
                raise ValueError(name)
            if name in ('src/payload.sha256', 'src/Sign.ps1', 'ps4gpu/set-stage.cmd', 'ps4gpu/set-stage.ps1'):
                if (ROOT / name).read_bytes() != data:
                    raise ValueError('Source differs from the locked driver kit: ' + name)
            if name.startswith(('Panel/', 'ps4gpu/', 'Gladius/', 'SoftwareGL/')) and name != 'Panel/Liverpool.exe':
                target = out / name
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(data)
    for line in (ROOT / 'src/payload.sha256').read_text().splitlines():
        device, name, expected = line.split()
        folder = {'9924': 'Gladius/9924', '9924-render': 'Gladius/9924/Render'}.get(device, 'ps4gpu')
        if digest(out / folder / name) != expected:
            raise ValueError(device + ' ' + name)
    for name in ('THIRD-PARTY.md', 'ACCELERATION.md', 'PS4-PRO.md', 'ENGINEERING.md', 'INSTALL.md'):
        (out / name).write_bytes((ROOT / name).read_bytes())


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
    cli.add_argument('--out', type=Path, default=BUILD / 'setup91')
    cli.add_argument('--smoke', action='store_true', help='also build a private, non-admin test installer')
    cli.add_argument('--smoke-only', action='store_true', help='build only the private installer')
    build(cli.parse_args())
