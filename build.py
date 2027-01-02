"""Build and exercise an offline KeePass plugin with pinned build inputs."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parent
OUT = ROOT / 'out'
LOCK = json.loads((ROOT / 'dependencies.json').read_text(encoding='utf-8'))
KP_SHA = '7ca115799a283dd437060d4ee9d91c1f413622fcf9e837e87de57ce4809fe93f'
PLUGIN = 'OtpBridge.dll'
LIBS = {'aforge': 'lib/AForge.dll', 'aforge.video': 'lib/AForge.Video.dll',
        'aforge.video.directshow': 'lib/AForge.Video.DirectShow.dll',
        'zxing.net': 'lib/net48/zxing.dll'}
FRAMEWORK = ['mscorlib', 'System', 'System.Core', 'System.Xml', 'System.Drawing', 'System.Windows.Forms', 'System.Runtime.Serialization']
WINDOWS = os.name == 'nt'
RUNTIME = [] if WINDOWS else ['mono']


def digest(data):
    return hashlib.sha256(data).hexdigest()


def restore(name, args):
    item = LOCK[name]
    path = args.cache / (item['sha256'] + '.zip')
    if not path.is_file() and not args.offline:
        print('Restore:', name, flush=True)
        with urllib.request.urlopen(item['url'], timeout=60) as response:
            data = response.read(64 * 1024 * 1024)
        if digest(data) != item['sha256']:
            raise ValueError('Download checksum mismatch: ' + name)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    if digest(path.read_bytes()) != item['sha256']:
        raise ValueError('Cache checksum mismatch: ' + name)
    return zipfile.ZipFile(path)


def run(cmd, cwd, **kwargs):
    subprocess.run([str(x) for x in cmd], cwd=cwd, check=True, timeout=150, **kwargs)


def build(tmp, args):
    with restore('microsoft.net.compilers.toolset', args) as z:
        for member in z.namelist():
            if member.startswith('tasks/net472/'):
                z.extract(member, tmp)
    refs = tmp / 'refs'
    refs.mkdir()
    with restore('net48', args) as z:
        for name in FRAMEWORK:
            (refs / (name + '.dll')).write_bytes(z.read('build/.NETFramework/v4.8/' + name + '.dll'))
    with restore('kp', args) as z:
        kp = z.read('KeePass.exe')
        if digest(kp) != KP_SHA:
            raise ValueError('Incorrect KeePass reference')
        (tmp / 'KeePass.exe').write_bytes(kp)
    with restore('cecil', args) as z:
        (tmp / 'Mono.Cecil.dll').write_bytes(z.read('lib/net40/Mono.Cecil.dll'))
    dlls = []
    for key, member in LIBS.items():
        name = Path(member).name
        with restore(key, args) as z:
            (tmp / name).write_bytes(z.read(member))
        dlls.append(name)
    cc = RUNTIME + [tmp / 'tasks/net472/csc.exe', '-nologo', '-noconfig', '-nostdlib', '-deterministic',
                    '-checked+', '-warnaserror+', '-optimize+', '-langversion:5', '-codepage:65001']
    cc += ['-r:refs/' + name + '.dll' for name in FRAMEWORK]
    run(cc + ['-r:Mono.Cecil.dll', '-out:Metadata.exe', ROOT / 'tests/Metadata.cs'], tmp)
    cc += ['-r:' + n for n in ['KeePass.exe'] + dlls]
    # Path ordering folds case on Windows, changing the order of Wizard.cs and Wizard.Results.cs.
    sources = sorted((ROOT / 'src').glob('*.cs'), key=lambda path: path.name)
    run(cc + ['-target:library', '-out:' + PLUGIN] + sources, tmp)
    run(RUNTIME + [tmp / 'Metadata.exe', PLUGIN, 'refs', '.'], tmp)
    print('Plugin SHA-256:', digest((tmp / PLUGIN).read_bytes()), flush=True)
    test_cc = cc + ['-r:' + PLUGIN, '-out:BridgeTests.exe']
    tests = [ROOT / 'tests' / f for f in ('Fixtures.cs', 'LiveTests.cs', 'NextTests.cs', 'InputTests.cs', 'LegacyTests.cs', 'BackupTests.cs', 'Updates.cs', 'Tests.cs')]
    run(test_cc + tests, tmp)
    shutil.copyfile(ROOT / 'version.txt', tmp / 'version.txt')
    for image in (ROOT / 'tests/images').glob('*.png'):
        shutil.copyfile(image, tmp / image.name)
    launcher = [] if WINDOWS else ['xvfb-run', '-a', '-s', '-screen 0 1280x900x24 -nolisten tcp']
    run(launcher + RUNTIME + [tmp / 'BridgeTests.exe', 'test'], tmp)
    # InternalsVisibleTo requires both runners to use the same assembly name.
    # Preserve the portable harness, not the Linux-only clipboard runner.
    portable = (tmp / 'BridgeTests.exe').read_bytes()
    if args.integration:
        # Never operate the interactive desktop's clipboard.
        run(test_cc + tests + [ROOT / 'tests/Integration.cs', ROOT / 'tests/SmartTests.cs', '-main:Go'], tmp)
        run(launcher + RUNTIME + [tmp / 'BridgeTests.exe'], tmp, env=dict(os.environ, OTP_TEST_XVFB='yes'))
    OUT.mkdir(exist_ok=True)
    (OUT / 'BridgeTests.exe').write_bytes(portable)
    for name in [PLUGIN, 'KeePass.exe', 'version.txt'] + dlls:
        shutil.copyfile(tmp / name, OUT / name)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--cache', type=Path, default=ROOT / '.cache')
    parser.add_argument('--offline', action='store_true', help='Require already cached packages')
    parser.add_argument('--integration', action='store_true', help='Also exercise UI and clipboard in Xvfb on Linux')
    options = parser.parse_args()
    if WINDOWS and options.integration:
        parser.error('Clipboard integration requires an isolated Xvfb session on Linux.')
    with tempfile.TemporaryDirectory(prefix='otp-build-') as work:
        # Expand Windows 8.3 TEMP aliases before KeePass loads the plugin by path.
        build(Path(work).resolve(strict=True), options)