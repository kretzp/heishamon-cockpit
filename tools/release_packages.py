"""Build, sign and verify local GitHub release assets. Never uploads files."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tarfile
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'installation'))
import release_client
import update_installation as updater

TARGETS = ('win-x64', 'linux-x64', 'linux-arm64')


def command(*args, **kwargs):
    subprocess.run(args, cwd=ROOT, check=True, **kwargs)


def metadata():
    version = json.loads((ROOT / 'web/package.json').read_text())['version']
    if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', version):
        raise ValueError('Expected a stable version.')
    if f'<Version>{version}</Version>' not in (ROOT / 'Directory.Build.props').read_text():
        raise ValueError('Frontend and backend versions differ.')
    if f'| {version}   | :white_check_mark: |' not in (ROOT / 'SECURITY.md').read_text():
        raise ValueError('Review supported versions in SECURITY.md.')
    return version


def manifest(archive, runtime, version):
    entries = {}
    files = set()
    with tarfile.open(archive, 'r:gz') as tar:
        for member in tar:
            if member.isdir():
                continue
            name = member.name.removeprefix('./')
            if not member.isfile() or name in files or '..' in Path(name).parts or Path(name).anchor:
                raise ValueError('Unexpected archive member: ' + name)
            files.add(name)
            if name.startswith(('app/data/', 'app/logs/', 'app/.git/')) or name.endswith(
                    ('.pfx', '.pem', '.key', '.db', '.sqlite', '.env', 'appsettings.Local.json')):
                raise ValueError('Private file: ' + name)
            with tar.extractfile(member) as stream:
                data = stream.read()
            if name == 'PACKAGE-INFO.txt':
                lines = data.decode().splitlines()
                if f'Version: {version}' not in lines or f'Target: {runtime}' not in lines:
                    raise ValueError('Incorrect package metadata.')
            if name == 'app/Cockpit.Web.deps.json':
                deps = json.loads(data)
                if ('Cockpit.Web/' + version not in deps['libraries']
                        or not deps['runtimeTarget']['name'].endswith('/' + runtime)):
                    raise ValueError('Wrong application identity.')
            if name == 'PACKAGE-INFO.txt' or name.startswith('app/'):
                entries[name] = hashlib.sha256(data).hexdigest()
    required = {'PACKAGE-INFO.txt', 'release_entry.py', 'update_installation.py',
                'app/wwwroot/index.html', 'app/Cockpit.Web.deps.json', 'app/SOURCE.txt',
                'app/LICENSE', 'app/THIRD-PARTY-NOTICES.md', 'app/third-party/inventory.json',
                'app/third-party/Waermewacht-LICENSE.txt'}
    if runtime == 'win-x64':
        required.update(['app/Cockpit.Web.exe', 'install.ps1', 'install-service.ps1', 'WinSW-LICENSE.txt',
                         'ensure-python.ps1', 'update-windows.ps1', 'app/update-windows.ps1'])
    else:
        required.update(['app/Cockpit.Web', 'install.sh', 'install-service.sh', 'app/update-linux.sh'])
    if runtime == 'linux-arm64':
        required.add('app/update-raspberry-pi.sh')
    if not required <= files:
        raise ValueError('Missing files: ' + str(required - files))
    return json.dumps(entries, sort_keys=True, separators=(',', ':')).encode('ascii')


def build(output, version):
    if output.exists():
        raise FileExistsError('Choose a fresh output directory.')
    command(sys.executable, 'tools/render_bootstrap.py', '--check')
    for pattern in ['test_release*.py', 'test_update_installation.py']:
        command(sys.executable, '-m', 'unittest', 'discover', '-s', 'tools', '-p', pattern)
    command('node', '--test', 'web/test-release-notes.mjs')
    command('dotnet', 'restore', 'Cockpit.slnx', '--locked-mode')
    command('dotnet', 'test', 'Cockpit.slnx', '--no-restore', '-c', 'Release', '-m:1')
    output.mkdir(parents=True)
    for runtime in TARGETS:
        command('node', 'tools/build-package.mjs', runtime, '--release',
                env={**os.environ, 'HPC_PACKAGE_OUTPUT': str(output)})
        archive = output / f'heishamon-cockpit-{runtime}.tar.gz'
        manifest(archive, runtime, version)
    command('dotnet', 'restore', 'Cockpit.slnx', '--locked-mode')


def sign(output, version, key):
    if key.is_relative_to(ROOT) or key.is_relative_to(output):
        raise ValueError('Keep signing keys outside the checkout and output.')
    public = Path(str(key) + '.pub').read_text().split()
    if 'cockpit-release ' + ' '.join(public[:2]) != release_client.SIGNER:
        raise ValueError('Wrong publisher key.')
    with tempfile.TemporaryDirectory() as work:
        paths = []
        for runtime in TARGETS:
            archive = output / f'heishamon-cockpit-{runtime}.tar.gz'
            inner = Path(work) / (archive.name + '.manifest')
            inner.write_bytes(manifest(archive, runtime, version))
            paths.extend([archive, inner])
        if any((output / (p.name + '.sig')).exists() for p in paths):
            raise FileExistsError('Sign only in a fresh output directory.')
        command('ssh-keygen', '-Y', 'sign', '-n', 'cockpit-package-v1', '-f', key, *paths)
        for inner in paths[1::2]:
            (output / (inner.name + '.sig')).write_bytes(Path(str(inner) + '.sig').read_bytes())


def verify(output, version):
    sums = []
    for runtime in TARGETS:
        with tempfile.TemporaryDirectory() as work:
            package = release_client.stage(Path(work), runtime, output)
            trust = Path(work) / 'verification.allowed-signers'
            trust.write_text(release_client.SIGNER + '\n', encoding='ascii')
            checked = updater.verify_package(Path(work) / 'verification', package)
            updater.check_release(package, runtime)
            name = f'heishamon-cockpit-{runtime}.tar.gz'
            if checked != manifest(output / name, runtime, version):
                raise ValueError('Archive differs from the signed application.')
            for extension in ['', '.sig', '.manifest.sig']:
                file = output / (name + extension)
                sums.append(updater.file_hash(file) + '  ' + file.name)
            print('Verified', runtime)
    (output / 'SHA256SUMS.txt').write_text('\n'.join(sums) + '\n', encoding='ascii', newline='\n')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('action', choices=['build', 'sign', 'verify', 'all'])
    parser.add_argument('output', type=Path)
    parser.add_argument('--key', type=Path)
    args = parser.parse_args()
    version = metadata()
    output = args.output.resolve()
    if args.action in ('sign', 'all') and not args.key:
        parser.error('Supply --key PATH for interactive signing.')
    if args.action in ('build', 'all'):
        build(output, version)
    if args.action in ('sign', 'all'):
        sign(output, version, args.key.resolve())
    if args.action != 'build':
        verify(output, version)
