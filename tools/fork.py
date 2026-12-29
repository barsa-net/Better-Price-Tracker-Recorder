"""Version and installer identity of this fork. See FORK.md.

recorder_msi.py and inspect_msi.py keep the original's names and codes, so its
new releases merge cleanly. identity() maps each of them to the fork's own.
"""
from pathlib import Path
import re
import uuid

# Never change this. Windows recognises the installed fork by codes made from it.
NAMESPACE = uuid.UUID('e77eb202-6a23-4cd5-9d21-3968813c2165')
PUBLISHER = 'Unofficial fork'
STARTUP = 'Better Price Tracker Recorder Home.lnk'  # also in FirstRun.cs
ROOT = Path(__file__).resolve().parents[1]


def revision():
    text = (ROOT / 'companion/BetterPriceTracker/Fork.cs').read_text(encoding='utf-8')
    number = int(re.search(r'const int HomeRevision=(\d+);', text).group(1))
    if not 0 < number < 100:
        raise SystemExit('HomeRevision must be from 1 to 99.')
    return number


def label(version):
    return f'{version}-home.{revision()}'


def msi_name(version):
    return f'Better-Price-Tracker-Recorder-{label(version)}-Setup.msi'


def installer_version(version):
    """Windows Installer compares three plain numbers, so 2.6.0-home.3 is 2.6.3 and 2.6.1-home.1 is 2.6.101."""
    major, minor, patch = map(int, version.split('.'))
    return f'{major}.{minor}.{patch*100+revision()}'


def code(name):
    return '{%s}' % str(uuid.uuid5(NAMESPACE, name)).upper()


def names(version):
    return {
        'Darnast': PUBLISHER,
        'Better Price Tracker Recorder': 'Better Price Tracker Recorder Home',
        'BPT|Better Price Tracker': 'BPTHOME|Better Price Tracker Home',
        'BPT|Better Price Tracker Recorder': 'BPTHOME|Better Price Tracker Recorder Home',
        'BPTREC~1.LNK|Darnast Better Price Tracker Recorder.lnk': 'BPTHOM~1.LNK|'+STARTUP,
        r'Software\Darnast\BetterPriceTracker': r'Software\BetterPriceTrackerHome',
        '{\\Heading}Better Price Tracker Recorder '+version: '{\\Heading}Better Price Tracker Home '+label(version),
        version: installer_version(version),
        version+'.0': f'{version}.{revision()}',
    }


def identity(version, product):
    original = (ROOT / 'tools/recorder_msi.py').read_text(encoding='utf-8')
    codes = {c: code(c) for c in re.findall(r'\{[0-9A-F]{8}(?:-[0-9A-F]{4}){3}-[0-9A-F]{12}\}', original)}
    codes[product] = code(label(version))  # a new product for every build
    return {**codes, **names(version)}


def stamp(source, target, version):
    """Windows replaces an installed EXE only when its file version goes up."""
    text = source.read_bytes().decode('utf-8')
    for old, new in ((f'AssemblyFileVersion("{version}.0")', f'AssemblyFileVersion("{version}.{revision()}")'),
                     (f'AssemblyInformationalVersion("{version}")', f'AssemblyInformationalVersion("{label(version)}")')):
        if text.count(old) != 1:
            raise SystemExit(f'Recorder.cs does not contain {old}')
        text = text.replace(old, new)
    target.write_bytes(text.encode('utf-8'))
    return target
