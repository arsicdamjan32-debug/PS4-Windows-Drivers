"""Package the read-only startup collector without drivers or an installer."""
from hashlib import sha256
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
output = root/'build/setup95/Liverpool-Startup-Diagnostics-v0.9.5.zip'
output.parent.mkdir(parents=True, exist_ok=True)
files = {name: (root/'native'/name).read_bytes()
         for name in ('collect-startup.ps1', 'collect-startup.cmd')}
files['README.txt'] = (
    'Liverpool 0.9.5 read-only startup diagnostics\r\n\r\n'
    'This ZIP contains no driver and performs no driver installation.\r\n'
    'Extract it on the affected PS4 and open collect-startup.cmd.\r\n'
    'Use Safe Mode after the previous failure. You do not need to repeat a failed Stage 8 boot.\r\n'
    'The tool prints the full report path in your temporary directory.\r\n'
    'Copy that report when reporting the console startup failure.\r\n'
    'An elevated Windows PowerShell session may be needed for protected startup records.\r\n'
    'Existing reports are never overwritten. Unavailable records remain explicit.\r\n\r\n'
    'The report contains startup receipts and allowlisted event metadata.\r\n'
    'It omits event messages, process names and event payload fields.\r\n'
    'No registry, boot policy, trust, clock, fan or GPU setting is changed.\r\n'
    'The reported physical console power-off remains unresolved.\r\n'
).encode('ascii')
files['SHA256SUMS.txt'] = ''.join(
    sha256(data).hexdigest()+'  '+name+'\n'
    for name, data in sorted(files.items())).encode('ascii')
with ZipFile(output.with_suffix('.tmp'), 'w', ZIP_DEFLATED) as archive:
    for name, data in sorted(files.items()):
        archive.writestr(name, data)
with ZipFile(output.with_suffix('.tmp')) as archive:
    if archive.testzip() or set(archive.namelist()) != set(files):
        raise ValueError('Diagnostic archive inventory or CRC mismatch')
    for name, data in files.items():
        if archive.read(name) != data:
            raise ValueError('Diagnostic archive mismatch for '+name)
output.with_suffix('.tmp').replace(output)
print(output)
print(sha256(output.read_bytes()).hexdigest())
