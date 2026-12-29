"""Create the multi-model kit without altering any earlier archives."""
from pathlib import Path
from hashlib import sha256
from zipfile import ZipFile, ZIP_DEFLATED
import re, subprocess, sys, struct
root=Path(__file__).resolve().parents[1]
family=root/'ps4gpu'
extra=root/'Gladius'
files={}
for line in (root/'src/payload.sha256').read_text().splitlines():
    did,name,digest=line.split()
    src=extra/'9924/Render' if did=='9924-render' else family if did!='9924' else extra/did
    file=src/name
    if sha256(file.read_bytes()).hexdigest()!=digest:raise ValueError('Rebuild payload catalog and panel: '+name)
    files[file.relative_to(root).as_posix()]=file
for did in ['9920','9922','9923','9924']:
    folder,name=(family,'ps4gpu') if did!='9924' else (extra/did,'ps4dod')
    info=(folder/(name+'.inf')).read_text()
    if set(re.findall(r'PCI\\VEN_1002&DEV_([0-9A-F]{4})',info))!=({'9920','9922','9923'} if did!='9924' else {did}):raise ValueError(did)
    img=folder/(name+'.sys')
    subprocess.run([sys.executable,root/'build/checkpe.py',img],check=True,stdout=subprocess.DEVNULL)
    if did=='9924':
        if struct.pack('<HH',0x1002,int(did,16)) not in img.read_bytes():raise ValueError('Missing kernel PCI ID '+did)
        if 'UserModeDriverName' in info or 'VulkanDriverName' in info:raise ValueError('Unexpected graphics engine')
    print(did,'verified image and model match')
subprocess.run([sys.executable,root/'native/test-render.py'],check=True)
for f in ['set-stage.cmd','set-stage.ps1','uninstall.cmd','uninstall.ps1','NOTICE.txt','ps4-liverpool.patch']:
    files['ps4gpu/'+f]=family/f
for f in (family/'licenses').rglob('*'):
    if f.is_file():files['ps4gpu/'+f.relative_to(family).as_posix()]=f
for f in ['NOTICE','LICENSE.md','THIRD-PARTY.md','telemetry.patch']:
    files['ps4gpu/'+f]=family/f
for f in ['telemetry.patch','adl.patch','adl.cmd','test.cmd','kit.py','pro-kit.py','catalog.py','SOURCES.md','family.py','stage.py','handoff.py','ps4_probe.h','ps4_probe_kernel.h','blit.py','fences.py','ps4_fence.h','ps4_frame_channel.h','test-present.cpp','test-present.cs','ps4_scanout.h','test-scanout.c','test-fence.c','ps4_blit.h','ps4_recovery.h','family.patch','gladius.patch','gladius3d.patch','gladius-radv.patch','gladius-gl.patch','gl.cmd','ps4_pixels.h','render.py','radv.cmd','test-render.py','test-umd.cmd','test-wow.cpp','gl32.cmd','radv32.cmd','test-gl.py','test-gl.cpp','test-radv.py','test-radv.c','test-radv.cpp','compat.py','compat.txt','panel-assets.py','loader.cmd','loader32.cmd','probe32.cmd','loader.py','loader_hash.h','loader_hash32.h','loader_test.py','build.py','display.py','gladius_probe.h','gladius_sdma.h','gladius_packets.h','ps4_model.h','ps4_start.h','ps4gpu_ioctl.h','ps4_metrics.h','ps4_counters.h','counters.py','test-models.py','test-start.c','test-query.c','test-frames.cpp','test-telemetry.cpp','pattern.vert','pattern.frag','pattern.hlsl','shaders.py','verify.ps1','test-engine.c','test-frame-copy.c','test-gladius.c','test-stage-plan.ps1','test-signing-plan.ps1']:
    files['native/'+f]=root/'native'/f
for f in ['lifecycle.py','ps4_sdma.h','test-lifecycle.py','test-lifecycle.c','test-sdma.py',
          'test-stage-record.py','test-stage-record.c','test-teardown.py','test-teardown.c',
          'test-sdma-blit.c','test-sdma-paging.c','test-sdma-recover.c','test-sdma-submit.c',
          'test-node0.py','test-node0.c']:
    files['native/'+f]=root/'native'/f
for f in ['collect-startup.ps1','collect-startup.cmd','package-diagnostics.py','test-collect-startup.ps1',
          'test-collect-power-events.ps1','uninstall.ps1','uninstall.cmd','test-uninstall-plan.ps1',
          'test-stage-launcher.ps1','test-source-patch.py',
          'test-visibility.py','test-visibility.c','test-game-launch.ps1',
          'test-dx9-pixels.cpp','test-pattern-check.cpp']:
    files['native/'+f]=root/'native'/f
for f in ['Liverpool.exe','LiverpoolGpu.dll','Compact.exe']:files['Panel/'+f]=root/'Panel'/f
for f in ['vulkan-1.dll','NOTICE.txt']:
    name='Panel/Vulkan/'+f
    if (root/name).read_bytes()!=(root/'build/loader/panel'/f).read_bytes():raise ValueError(name)
    files[name]=root/name
pin=bytes(int(s,16) for s in re.findall(r'0x([0-9a-f]{2})',(root/'native/loader_hash.h').read_text()))
if sha256(files['Panel/Vulkan/vulkan-1.dll'].read_bytes()).digest()!=pin:raise ValueError('Vulkan loader hash')
wow={line.split('  ',1)[1]:line.split('  ',1)[0] for line in (root/'build/probe32.sha256').read_text().splitlines()}
if set(wow)!={'Probe.exe','LiverpoolGpu.dll'}:raise ValueError('WOW64 catalog')
for name,digest in wow.items():
    file=root/'Panel/Win32'/name
    if sha256(file.read_bytes()).hexdigest()!=digest:raise ValueError(name)
    files['Panel/Win32/'+name]=file
for name in ['NOTICE.txt','vulkan-1.dll']:
    file=root/'Panel/Win32/Vulkan'/name
    if file.read_bytes()!=(root/'build/loader/panel32'/name).read_bytes():raise ValueError('WOW64 loader')
    files['Panel/Win32/Vulkan/'+name]=file
pin32=bytes(int(s,16) for s in re.findall(r'0x([0-9a-f]{2})',(root/'native/loader_hash32.h').read_text()))
if sha256(files['Panel/Win32/Vulkan/vulkan-1.dll'].read_bytes()).digest()!=pin32:raise ValueError('WOW64 loader hash')
soft={line.split('  ',1)[1]:line.split('  ',1)[0] for line in (root/'build/softgl.sha256').read_text().splitlines()}
if set(soft)!={'SoftGL.exe','opengl32.dll','ps4gpu_gl.dll'}:raise ValueError('SoftwareGL catalog')
for name,digest in soft.items():
    file=root/'SoftwareGL'/name
    if sha256(file.read_bytes()).hexdigest()!=digest:raise ValueError(name)
    files['SoftwareGL/'+name]=file
files['SoftwareGL/README.txt']=root/'native/compat.txt'
for f in (root/'src').iterdir():
    if f.is_file() and (f.suffix in ('.cs','.cpp','.h') or f.name in ('Sign.ps1','payload.sha256')): files['src/'+f.name]=f
for name in ('Build.cmd','Liverpool.proj','CMakeLists.txt','ENGINEERING.md'): files[name]=root/name
files['INSTALL.md']=root/'INSTALL.md'
files['docs/VALIDATION-0.9.5.md']=root/'docs/VALIDATION-0.9.5.md'
files['docs/CHANGES-0.9.5.md']=root/'docs/CHANGES-0.9.5.md'
files['README.md']=root/'ACCELERATION.md'
files['ACCELERATION.md']=root/'ACCELERATION.md'
files['PS4-PRO.md']=root/'PS4-PRO.md'
files['THIRD-PARTY.md']=root.parent/'PS4-Windows-Drivers/THIRD-PARTY.md'
# Never overwrite the pinned 0.9.0 installer input with a portable build.
path=root/'Liverpool-v0.9.5-test.1.zip'
manifest={}
with ZipFile(path.with_suffix('.tmp'),'w',ZIP_DEFLATED,compresslevel=3) as z:
    for key,file in sorted(files.items()):
        data=file.read_bytes()
        manifest[key]=sha256(data).hexdigest()
        z.writestr(key,data)
    z.writestr('SHA256SUMS.txt',''.join(f'{h}  {k}\n' for k,h in manifest.items()))
with ZipFile(path.with_suffix('.tmp')) as z:
    for k,h in manifest.items():
        if sha256(z.read(k)).hexdigest()!=h:raise ValueError(k)
path.with_suffix('.tmp').replace(path)
print(path,len(manifest),'payload files checked',sha256(path.read_bytes()).hexdigest())
