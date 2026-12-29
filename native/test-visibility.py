"""Exercise the generated no-modeset visibility fallback without installing it."""
from pathlib import Path
import subprocess as sp
from tempfile import TemporaryDirectory

root=Path(__file__).resolve().parents[1]
build=root/'build'
source=build/'family/source'

def function(code,name):
    start=code.index(name)
    return code[start:code.index('\n}',start)+2]+'\n'

display=(source/'display.c').read_text()
wddm=(source/'wddm.c').read_text()
if 'static NTSTATUS Ps4BlankLegacy(' in display:
    body=function(wddm,'static BOOLEAN Ps4HideLegacyLocked(')+function(wddm,'NTSTATUS Ps4HideLegacy(')
    body+=function(display,'static NTSTATUS Ps4BlankLegacy(')
    assert 'status=Ps4BlankLegacy(device);' in display
else:
    # Extract the actual old branch to demonstrate its missing copy exclusion.
    start=display.index('    else if (!Visibility->Visible && device->Framebuffer != NULL) {')
    end=display.index('\n    }',start)
    branch=display[display.index('{',start)+1:end]
    body='static NTSTATUS Ps4BlankLegacy(BC250_DEVICE* device) {'+branch+'\nreturn STATUS_SUCCESS;\n}\n'

with TemporaryDirectory(dir=build,prefix='test-visibility-') as tmp:
    folder=Path(tmp)
    (folder/'visibility.inc').write_text(body)
    exe=folder/'test-visibility.exe'
    sp.run([build/'llvm-mingw-20261215-ucrt-x86_64/bin/clang.exe','-std=c11','-O2','-I',folder,
            root/'native/test-visibility.c','-o',exe],check=True)
    sp.run([exe],check=True,timeout=10)
