"""Negative controls for stale kernel builds, mismatched catalogs and wrong machines."""
from pathlib import Path
import runpy
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import sys

setup = Path(__file__).resolve().parent
builder = runpy.run_path(str(setup / 'build.py'))
root = builder['ROOT']
kit = Path(sys.argv[1]) if len(sys.argv)>1 else root / builder['KIT']


def reject(message, call, *args):
    try:
        call(*args)
    except ValueError:
        return
    raise AssertionError(message)


if __name__ == '__main__':
    catalog = builder['catalog']
    check = builder['validate_changes']
    with ZipFile(kit) as archive:
        old = catalog(archive.read('src/payload.sha256'))
        raw = (root / 'src/payload.sha256').read_bytes()
        current = catalog(raw)
        assert len(old) == len(current) == 102
        reject('duplicate entry', catalog, raw + raw.splitlines(keepends=True)[0])
        reject('path traversal', catalog, raw.replace(b'ps4gpu.inf', b'../ps4gpu.inf', 1))
        reject('old payload', check, old, old)
        check(old, current)
        for key in current:
            device, name = key
            changed = current.copy()
            if name.endswith(('.sys','.inf')):
                changed[key] = old[key]
            else:
                changed[key] = 'a' * 64
            reject('unapproved change or omission in '+str(key), check, old, changed)
        for key in [('9920','ps4gpu.inf'), ('9924','ps4dod.sys'), ('9924-render','ps4gpu.sys')]:
            missing = current.copy()
            del missing[key]
            reject('missing entry '+str(key), check, old, missing)
        for folder, (device, name, obj, version) in builder['KERNELS'].items():
            image = (root / folder / (name+'.sys')).read_bytes()
            inf = (root / folder / (name+'.inf')).read_bytes()
            verify = builder['verify_kernel']
            verify(device, name, version, inf, image)
            reject('obsolete INF', verify, device, name, version, archive.read(folder+'/'+name+'.inf'), image)
            reject('truncated binary', verify, device, name, version, inf, image[:32])
            reject('wrong models', verify, device, name, version, inf.replace(b'DEV_99', b'DEV_77'), image)
            reject('invalid service', verify, device, 'ps4other', version, inf, image)
        # A new C# panel can compile against an old P/Invoke declaration while
        # its native DLL silently comes from the pinned engine archive. Check
        # the actual native files and reject the previous probe generation.
        native = builder.get('NATIVE_PANEL')
        assert native is not None, 'The installer must replace its native panel helpers with current builds'
        validate_panel = builder['validate_native_panel']
        with TemporaryDirectory(dir=root/'build') as temp:
            for name, machine in native.items():
                fresh = (root/name).read_bytes()
                validate_panel(root/name, machine, name)
                reject('wrong native helper architecture '+name, validate_panel, root/name,
                       0x14c if machine==0x8664 else 0x8664, name)
                old_file = Path(temp)/Path(name).name
                old_file.write_bytes(archive.read(name))
                reject('old native panel helper '+name, validate_panel, old_file, machine, name)
                old_file.write_bytes(fresh[:32])
                reject('truncated native helper '+name, validate_panel, old_file, machine, name)
        with TemporaryDirectory(dir=root/'build') as temp:
            out=Path(temp)/'app'
            builder['stage'](kit,out)
            assert all((out/folder/(name+'.sys')).read_bytes() == (root/folder/(name+'.sys')).read_bytes()
                       for folder, (_,name,_,_) in builder['KERNELS'].items())
            assert (out/'ps4gpu/set-stage.ps1').read_bytes()==(root/'ps4gpu/set-stage.ps1').read_bytes()
            assert (out/'native/collect-startup.ps1').read_bytes()==(root/'native/collect-startup.ps1').read_bytes()
            assert (out/'native/collect-startup.cmd').read_bytes()==(root/'native/collect-startup.cmd').read_bytes()
            assert (out/'ps4gpu/uninstall.ps1').read_bytes()==(root/'native/uninstall.ps1').read_bytes()
            assert (out/'ps4gpu/uninstall.cmd').read_bytes()==(root/'native/uninstall.cmd').read_bytes()
            assert (out/'ps4gpu/set-stage.cmd').read_bytes()==(root/'ps4gpu/set-stage.cmd').read_bytes()
            assert (out/'docs/VALIDATION-0.9.5.md').read_bytes()==(root/'docs/VALIDATION-0.9.5.md').read_bytes()
            assert (out/'docs/CHANGES-0.9.5.md').read_bytes()==(root/'docs/CHANGES-0.9.5.md').read_bytes()
            assert all((out/name).read_bytes()==(root/name).read_bytes() for name in native)
            assert not any(p.suffix in ('.cat','.pfx','.pem','.log','.pdb') for p in out.rglob('*'))
    print('PASS all 102 payload entries, 3 kernel packages, 3 current native panel helpers, stale, foreign, duplicate and incomplete input rejection')
