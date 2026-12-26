import json,subprocess as sp
from pathlib import Path
entry=next(x for x in json.loads(Path('compile_commands.json').read_text()) if x['file'].endswith('radv_wddm2_caps.c'))
args=entry['command'].split('"/Fd')[0].replace('"/showIncludes"','')
sp.run(args+' /c /Fotest-radv.obj ../../../native/test-radv.c',check=True)
sp.run(['lld-link','/nologo','/out:test-radv.exe','/opt:ref','test-radv.obj',entry['output'],*map(str,Path('.').rglob('*.a')),'synchronization.lib','kernel32.lib','advapi32.lib','user32.lib','shell32.lib','ole32.lib','gdi32.lib','bcrypt.lib','ws2_32.lib'],check=True)
sp.run(['./test-radv.exe'],check=True)
