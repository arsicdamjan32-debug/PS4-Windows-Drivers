"""Build the PS4 kernel miniport on Windows using the pinned upstream build recipe."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from subprocess import run
from hashlib import sha256
import re, sys, shutil, runpy
dod = "--display-only" in sys.argv

pro = "--gladius" in sys.argv
render = "--pro3d" in sys.argv
family = render or pro or "--family" in sys.argv
root = Path(__file__).resolve().parents[1]
b = root / 'build'
src = b / 'base'
kit = b / 'microsoft.windows.wdk.x64/c'
ki = kit / 'Include/10.0.26100.0'
si = b / 'microsoft.windows.sdk.cpp/c/Include/10.0.26100.0'
lib = kit / 'Lib/10.0.26100.0/km/x64'
llvm = b / 'llvm-mingw-20261215-ucrt-x86_64/bin'
out, obj = root / 'experimental', b / 'obj'
if dod:
    out, obj = root/'Drivers', b/'dod'
if family:
    out, obj = (root/'Gladius/9924',b/'pro') if pro else (root/'ps4gpu',b/'family')
if render:
    out,obj=root/'Gladius/9924/Render',b/'pro3d'
    src=Path(shutil.copytree(src,obj/'tree',dirs_exist_ok=True))
for folder in [out, obj]: folder.mkdir(exist_ok=True,parents=True)
script = (b/'upstream.sh').read_text()
clang = [llvm/'clang-23.exe','--driver-mode=cl','--target=x86_64-pc-windows-msvc']
def group(name):
    return re.search('^'+name+'="([^"]+)"', script, re.M)[1].split()
flags = [s.replace('$HERE',str(b)).replace('$KI',str(ki)).replace('$SI',str(si))
         if 'KIT_UCODE' not in s else '/DPS4GPU_KIT_UCODE=0' for s in group('FLAGS')]
files = [(x,[]) for x in (src/'driver/kmd').glob('*.c')]
files.append((src/'driver/common/board/board_identity.c', []))
for var, folder, extra in [('SHIM','shim',[]),('SHIMGFX','shim',['/Idriver/shim','/TC']),('IMPORT','amdgpu-import',['/TC'])]:
    files.extend((src/'driver'/folder/(name+'.c'),extra) for name in group(var))
if len({x.stem for x,_ in files})!=len(files) or len(files)!=168:
    raise ValueError(f'Unexpected source list ({len(files)})')

if dod:
    display=runpy.run_path(str(root/'native/display.py'))
    generated=display['generate'](root,src,obj)
    flags.append('/I'+str(src/'driver/kmd'))
    files=[(generated/f.name if f.name=='liverpool_hw.c' else f,extra) for f,extra in files if f.name!='liverpool.c']

if family:
    overlay=runpy.run_path(str(root/'native/family.py'))
    generated=overlay['generate'](root,src,obj,pro)
    if render:
        gladius=runpy.run_path(str(root/'native/render.py'))
        gladius['generate'](root,src,generated)
    flags.extend(['/I'+str(src/'driver/kmd'),'/I'+str(root/'native')])
    if pro:flags.append('/DPS4_DOD_ID=0x9924')
    files=[(generated/f.name if (generated/f.name).exists() else f,extra) for f,extra in files]

def compile_unit(item):
    path, extra = item
    dest = obj/(path.stem+'.obj')
    run([*clang,*flags,*extra,path,'/Fo'+str(dest)], check=True, cwd=src)
    return dest

print('Compiling',len(files),'translation units plus CRT',flush=True)
with ThreadPoolExecutor(4) as pool:
    objects = list(pool.map(compile_unit,files))
crt = obj/'ps4gpu_crt.obj'
run([*clang,'/nologo','/c','/O2','/GS-','/kernel','-fno-builtin',b/'crt.c','/Fo'+str(crt)],check=True)
libs = [lib/(s+'.lib') for s in 'aux_klib displib ntoskrnl hal bufferoverflowfastfailk libcntpr ntstrsafe cng'.split()]
def link(objects,folder,name):
    image = folder/(name+'.sys')
    run([llvm/'ld.lld.exe','-flavor','link','/nologo','/driver','/subsystem:native,10.00','/entry:DriverEntry',
         '/machine:x64','/nodefaultlib','/release','/opt:ref','/merge:.rdata=.text','/tsaware:no',
         '/section:.text,ERP','/section:.data,RWP','/section:.pdata,RP','/debug','/pdb:'+str(folder/(name+'.pdb')),
         '/pdbaltpath:'+name+'.pdb',*sorted(objects+[crt]),*libs,'/out:'+str(image)],check=True)
    run([sys.executable,b/'checkpe.py',image],check=True)
    for f in ['NOTICE','LICENSE.md','THIRD-PARTY.md']: shutil.copy2(src/f,out/f)
    shutil.copy2(root/'native/telemetry.patch',out/'telemetry.patch')
    return image
if dod:
    for did in display['MODELS']:
        folder=out/did
        folder.mkdir(exist_ok=True)
        target=compile_unit((generated/'liverpool.c',['/DPS4_DOD_ID=0x'+did]))
        image=link(objects+[target],obj,'ps4dod'+did)
        shutil.copy2(image,folder/'ps4dod.sys')
        display['make_inf'](root,did,folder)
        print(did,sha256(image.read_bytes()).hexdigest())
    shutil.copy2(root/'native/display-only.patch',out/'display-only.patch')
elif family:
    image=link(objects,obj,'ps4dod' if pro else 'ps4gpu')
    shutil.copy2(image,out/image.name)
    if render:gladius['package'](root,out)
    else:overlay['package'](root,out,pro)
    print(image,sha256(image.read_bytes()).hexdigest())
else:
    image=link(objects,b,'ps4gpu')
    shutil.copy2(image,out/image.name)
    print('Experimental image, unsigned. SHA256',sha256(image.read_bytes()).hexdigest())
