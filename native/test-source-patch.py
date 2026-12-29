"""Check patch application inside the checkout's ignored build source directories."""
from pathlib import Path
from tempfile import TemporaryDirectory
import subprocess
import sys


root = Path(__file__).resolve().parents[1]
build = root / 'build'
git = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else build / 'git/cmd/git.exe'


def run(folder, *arguments):
    return subprocess.run([git, '-C', folder, *arguments], check=True,
                          capture_output=True, text=True)


with TemporaryDirectory(dir=build, prefix='source-patch-') as temporary:
    checkout = Path(temporary)
    run(checkout, 'init', '--quiet')
    (checkout / '.gitignore').write_text('/build/\n', encoding='ascii')
    source = checkout / 'build/base'
    source.mkdir(parents=True)
    target = source / 'sample.c'
    original = 'int value = 1;\n'
    updated = 'int value = 2;\n'
    target.write_text(original, encoding='ascii')
    patch = checkout / 'change.patch'
    patch.write_text('diff --git a/sample.c b/sample.c\n'
                     '--- a/sample.c\n+++ b/sample.c\n'
                     '@@ -1 +1 @@\n-int value = 1;\n+int value = 2;\n', encoding='ascii')

    # A zero return code from Git alone does not prove that a patch was applied.
    run(source, 'apply', '--check', str(patch))
    run(source, 'apply', str(patch))
    assert target.read_text() == original, 'Nested invocation behavior changed'
    print('PASS reproduced a successful nested invocation that skips the patch')

    run(checkout, 'apply', '--directory=build/base', '--check', str(patch))
    assert target.read_text() == original, 'Dry run changed the source'
    print('PASS root invocation dry run validates the explicit destination')

    run(checkout, 'apply', '--directory=build/base', str(patch))
    assert target.read_text() == updated, 'Explicit destination was not patched'
    run(checkout, 'apply', '--directory=build/base', '--reverse', '--check', str(patch))
    print('PASS explicit destination changes the source and reverse check succeeds')
