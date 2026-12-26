"""Run on a Windows desktop. The legacy migration fixtures are optional.
Only fixture builds run. Old binaries are used as metadata for test shortcuts.
"""
from pathlib import Path
import hashlib
import os
import subprocess
import sys
import tempfile
import zipfile

root = Path(__file__).resolve().parents[1]
if len(sys.argv) not in (1,4):
    raise SystemExit('Optional inputs: 2.4.0 source root, 2.4.0 ZIP, 2.5.0 Portable ZIP')
if len(sys.argv) == 4:
    oldroot, oldzip, portable = map(Path, sys.argv[1:])
csc = Path(os.environ['SystemRoot']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
scratch = Path(tempfile.mkdtemp(prefix='upgrade-', dir=root / 'dist'))
newexe = scratch / 'Programs/Better Price Tracker/BPTRecorder.exe'
oldexe = scratch / 'Downloads/2.4.0 (1)/BPTRecorder.exe'
portexe = scratch / 'Downloads/2.5.0 Portable/BPTRecorder.exe'


def compile_app(src, path, old=False):
    src = src.resolve() / 'companion/BetterPriceTracker'
    path.parent.mkdir(parents=True, exist_ok=True)
    args = [csc, '/nologo', '/codepage:65001', '/main:TestRecorder', '/out:'+str(path), '/define:BPT_TEST']
    if old:
        args.append('/define:OLD')
    args += ['/r:'+v+'.dll' for v in ['System.Windows.Forms','System.Drawing','System.Web.Extensions','Microsoft.CSharp']]
    args += ['/resource:'+str(p)+','+p.name for p in src.iterdir()
             if p.name in ('Items.txt','Alchemy.txt','Enchanting.txt','BetterPriceTracker.ico')]
    files = list(src.glob("*.cs"))
    if not old:
        real = src / "Recorder.cs"
        code = real.read_text(encoding="utf-8")
        assert code.count("tray.Visible=true;")==1
        fake = scratch / "TestTray.cs"
        fake.write_text(code.replace("tray.Visible=true;","tray.Visible=false;"), encoding="utf-8")
        files[files.index(real)] = fake
    subprocess.run([*args, *files, root / 'tests/upgrade_windows.cs'], check=True, cwd=scratch)


def run(path, cwd, *args):
    cwd.mkdir(exist_ok=True)
    subprocess.run([path, *args], check=True, cwd=cwd, timeout=45)


compile_app(root, newexe)
run(newexe, scratch / 'clean')
run(newexe, scratch / 'fresh', 'install')
if len(sys.argv) == 1:
    print('PASS clean setup. Optional historical migration fixtures skipped.')
    sys.exit(0)
compile_app(oldroot, oldexe, True)
run(oldexe, scratch)
run(oldexe, scratch / "edge")
for target, package, digest in [
    (oldexe, oldzip, '7c438f8316a3cebf8023548f96f292c26bffbbb314813caa3db3c8cef29df5c6'),
    (portexe, portable, 'd890a102c34a273718037771e4fe65cf01bdd40135eee0c9947f5dc183213bd9')
]:
    data = zipfile.ZipFile(package).read('BPTRecorder.exe')
    assert hashlib.sha256(data).hexdigest() == digest
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(data)
run(newexe, scratch, "upgrade")
run(newexe, scratch, "background")
import shutil
shutil.copytree(scratch / 'Downloads', scratch / 'edge/Downloads')
run(newexe, scratch / 'edge')

