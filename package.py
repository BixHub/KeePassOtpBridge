"""Package the tested DLL and matching Git source. No upload or installation."""
import io
from pathlib import Path
import subprocess
import zipfile
from build import OUT, ROOT, PLUGIN, digest

NAME = 'Bix-KeePassOTP-2.1.2'
LIBRARIES = {'zxing.dll': '52f00a43f9574a411009899a6236f3efb5b597fbae0f3163dfec9cbb0c1f4d38', 'AForge.dll': '966a474060a8aca70c73ba09d0b6fe2353035961c7107b9003ef879c010ff8da', 'AForge.Video.dll': 'bafa6ed04ca2782270074127a0498dde022c2a9f4096c6bb2b8e3c08bb3d404d', 'AForge.Video.DirectShow.dll': '666d44798d94eafa1ed21af79e9bc0293ffd96f863ab5d87f78bcee9ef9ffd6b'}


def git(*args):
    return subprocess.check_output(['git', *args], cwd=ROOT)


def checksums(files):
    return ''.join(f'{digest(data)}  {name}\n' for name, data in sorted(files.items())).encode()


def archive(items):
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, 'w') as z:
        for name, data in sorted(items.items()):
            info = zipfile.ZipInfo(name, (2026, 12, 28, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            z.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    with zipfile.ZipFile(buf) as z:
        if sorted(z.namelist()) != sorted(items) or any(z.read(n) != b for n, b in items.items()):
            raise ValueError('Package verification failed')
    return buf.getvalue()


def main():
    if git('status', '--porcelain', '--untracked-files=all'):
        raise SystemExit('A clean checkout is required')
    with zipfile.ZipFile(io.BytesIO(git('archive', '--format=zip', 'HEAD'))) as z:
        source = {n: z.read(n) for n in z.namelist() if not n.endswith('/')}
    target = {n: b for n, b in source.items() if n.startswith(('third-party/', 'docs/images/')) or
              n in ('README.md', 'README.de.md', 'LICENSE', 'THIRD-PARTY.md', 'SECURITY.md', 'CHANGELOG.md', 'BUILD.md')}
    for name, expected in {**LIBRARIES, PLUGIN: source['release.sha256'].decode().strip()}.items():
        data = (OUT / name).read_bytes()
        if digest(data) != expected:
            raise ValueError('Wrong binary: ' + name)
        target['OtpBridge/' + name] = data
    target['SHA256SUMS.txt'] = checksums(target)
    files = {NAME + '-Windows.zip': archive(target), NAME + '-Source.zip': archive(source)}
    files['SHA256SUMS.txt'] = checksums(files)
    for name, data in files.items():
        (OUT / name).write_bytes(data)
    print(files['SHA256SUMS.txt'].decode(), end='')


if __name__ == '__main__':
    main()
