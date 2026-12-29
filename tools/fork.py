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


def files_in_use(add):
    """Ask to close a recorder that is still running, instead of error 2803.

    Windows opens MsiRMFilesInUse by its reserved name and fills the list through
    a reserved property. That fails unless another window is open during the
    installation, so Progress is required. Continue does not check again: a Retry
    makes Windows search all programs, which takes about a minute.
    """
    name = 'MsiRMFilesInUse'
    add('Dialog', ('Progress', 50, 50, 352, 80, 1, '[ProductName]', 'Body', None, None),
        (name, 50, 50, 352, 179, 19, '[ProductName]', 'Continue', 'Continue', 'Cancel'))
    add('Control',
        ('Progress', 'Body', 'Text', 15, 15, 322, 18, 3, None, 'Please wait...', None, None),
        ('Progress', 'Bar', 'ProgressBar', 15, 38, 322, 12, 65537, None, None, None, None),
        (name, 'Heading', 'Text', 15, 12, 325, 24, 3, None, '{\\Heading}The recorder is still running', None, None),
        (name, 'Body', 'Text', 15, 43, 322, 42, 3, None,
         'Right-click its tray icon and choose Exit recorder. Click Continue only after the icon is gone, or the installation can fail. These programs are using the files:', None, None),
        (name, 'List', 'ListBox', 15, 89, 322, 44, 7, 'FileInUseProcess', None, None, None),
        (name, 'Continue', 'PushButton', 175, 143, 78, 21, 3, None, 'C&ontinue', 'Cancel', None),
        (name, 'Cancel', 'PushButton', 260, 143, 78, 21, 3, None, '&Cancel', 'Continue', None))
    add('ControlEvent', (name, 'Continue', 'EndDialog', 'Return', '1', 1),
        (name, 'Cancel', 'EndDialog', 'Exit', '1', 1))
    add('EventMapping', ('Progress', 'Bar', 'SetProgress', 'Progress'))
    add('InstallUISequence', ('Progress', None, 1250))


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
