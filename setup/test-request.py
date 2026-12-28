"""Run the current panel's first-install request code against in-memory devices."""
from pathlib import Path
import os
import subprocess
from tempfile import TemporaryDirectory

SETUP = Path(__file__).resolve().parent
SRC = SETUP.parent / 'src'
ALIASES = '''using Registry = MockRegistry;
using RegistryKey = MockKey;
using RegistryValueKind = MockKind;'''


def source(name):
    return (SRC / name).read_text(encoding='utf-8-sig')


def once(text, marker):
    if text.count(marker) != 1:
        raise ValueError('Unexpected source layout near ' + marker)
    return text.index(marker)


def sources():
    # Keep the real eligibility, receipt, guard and commit logic. Omit the
    # system enumeration, signing, elevation and driver installation paths.
    device = source('ConsoleDevice.cs')
    yield 'ConsoleDevice.cs', device[:once(device, '    [DllImport("kernel32.dll")]')] + '}\n'
    startup = source('Startup.cs')
    clock = '[DllImport("kernel32.dll")] static extern ulong GetTickCount64();'
    once(startup, clock)
    yield 'Startup.cs', startup.replace(clock, 'static ulong GetTickCount64(){return 400000UL;}')
    install = source('Install.cs')
    body = install[once(install, '    static void FlushStage('):once(install, '    internal static int Stage(')]
    # Inject flush failures without ever opening a real registry handle. A
    # synthetic clock lets the missing-state case exhaust its bounded retries.
    for marker, replacement in [('RegFlushKey(key.Handle)', 'key.Flush()'),
                                ('System.Threading.Thread.Sleep', 'RequestSmoke.Pause'),
                                ('static void PublishRequest(', 'internal static void PublishRequest(')]:
        once(body, marker)
        body = body.replace(marker, replacement)
    method = '    static int RequestOnFirstInstall('
    once(body, method)
    yield 'Install.cs', ('using System;\nusing System.IO;\nusing Microsoft.Win32;\ninternal static class Install {\n'
                         + body.replace(method, '    internal static int RequestOnFirstInstall(') + '}\n')
    yield 'InstallResult.cs', source('InstallResult.cs')
    yield 'RequestSmoke.cs', (SETUP / 'RequestSmoke.cs').read_text(encoding='utf-8-sig')


def run():
    compiler = Path(os.environ['SystemRoot']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    with TemporaryDirectory(prefix='liverpool-request-') as folder:
        work = Path(folder)
        files = []
        for name, text in sources():
            text = text.replace('using Microsoft.Win32;', ALIASES)
            if any(marker in text for marker in ('Microsoft.Win32', 'DllImport', 'Process.Start', 'newdev.dll')):
                raise ValueError('Unexpected system access in ' + name)
            (work / name).write_text(text, encoding='utf-8')
            files.append(name)
        program = work / 'RequestSmoke.exe'
        subprocess.run([compiler, '/nologo', '/langversion:5', '/codepage:65001', '/nowarn:0649',
                        '/out:' + str(program), *files], cwd=work, check=True)
        subprocess.run([program], cwd=work, check=True, timeout=30)


if __name__ == '__main__':
    run()
