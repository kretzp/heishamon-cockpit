"""Run standalone launchers with local assets and throwaway keys only."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile
import unittest

SCRIPTS = Path(__file__).resolve().parents[1] / "installation"
sys.path.insert(0, str(SCRIPTS))
import release_client as client
import update_installation as updater


class LauncherTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="release test ")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.windows = os.name == 'nt'
        import platform
        self.arm = platform.machine().lower() in ('aarch64', 'arm64')
        self.runtime = 'win-x64' if self.windows else ('linux-arm64' if self.arm else 'linux-x64')
        self.script = 'windows.ps1' if self.windows else ('raspberry-pi.sh' if self.arm else 'linux.sh')
        self.target = self.root / 'install with spaces'
        self.trust = self.root / 'install with spaces.allowed-signers'
        key = self.root / 'fixture'
        subprocess.run(['ssh-keygen', '-q', '-t', 'ed25519', '-N', '', '-f', str(key)], check=True)
        self.signer = 'cockpit-release ' + ' '.join(key.with_suffix('.pub').read_text().split()[:2])
        self.launcher = self.root / ('bootstrap-' + self.script)
        self.launcher.write_text((SCRIPTS / self.launcher.name).read_text().replace(client.SIGNER, self.signer), encoding='utf8')
        self.payload = self.root / "payload"
        app = self.payload / 'app'
        app.mkdir(parents=True)
        for file in ('release_entry.py', 'update_installation.py'):
            shutil.copyfile(SCRIPTS / file, self.payload / file)
        shutil.copyfile(self.launcher, app / ('update-' + self.script))
        self.executable = 'Cockpit.Web.exe' if self.windows else 'Cockpit.Web'
        (app / self.executable).write_text('dummy executable')
        self.deps = 'Cockpit.Web.deps.json'
        (app / self.deps).write_text('{"runtimeTarget":{"name":"net10.0/' + self.runtime + '"},"libraries":{"Cockpit.Web/1.4.0":{}}}')
        (self.payload / 'PACKAGE-INFO.txt').write_text('Version: 1.4.0\nTarget: ' + self.runtime + '\n')
        # Never execute an application or request service installation.
        if self.windows:
            (self.payload / 'install.ps1').write_text(
                'param($InstallDirectory)\nCopy-Item "$PSScriptRoot/app" $InstallDirectory -Recurse\n'
                'New-Item -ItemType Directory -Path "$InstallDirectory/data" | Out-Null\n')
        else:
            (self.payload / 'install.sh').write_text(
                'set -eu\ncp -R "$(dirname "$0")/app" "$1"\nmkdir "$1/data"\n')
        self.archive = self.root / ('heishamon-cockpit-' + self.runtime + '.tar.gz')
        with tarfile.open(self.archive, 'w:gz') as archive:
            archive.add(self.payload, arcname='.')
        manifest = Path(str(self.archive) + '.manifest')
        manifest.write_bytes(updater.package_manifest(self.payload))
        subprocess.run(['ssh-keygen', '-Y', 'sign', '-n', 'cockpit-package-v1', '-f', str(key),
                        str(self.archive), str(manifest)], check=True, capture_output=True)
        self.signature = Path(str(manifest) + '.sig')

    def launch(self, installed=False, update=False):
        script = self.target / ('update-' + self.script) if installed else self.launcher
        if self.windows:
            args = ['powershell.exe', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', str(script)]
            if update:
                args.append('-Update')
            if not installed:
                args.extend(['-InstallDirectory', str(self.target)])
            args.extend(['-Assets', str(self.root)])
        else:
            args = ['sh', str(script)]
            if update:
                args.append('--update')
            if not installed:
                args.append(str(self.target))
            args.extend(['--assets', str(self.root)])
        return subprocess.run(args, timeout=40, capture_output=True, text=True, cwd=self.target if installed else self.root)

    def test_signed_install_and_installed_update_refuses_replay(self):
        result = self.launch()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(self.signer, self.trust.read_text().strip())
        self.assertTrue((self.target / self.executable).exists())
        repeat = self.launch(installed=True)
        self.assertNotEqual(0, repeat.returncode)
        self.assertIn('Already up to date', repeat.stderr + repeat.stdout)

    def test_changed_archive_fails_before_setup(self):
        with self.archive.open('ab') as stream:
            stream.write(b'changed setup')
        result = self.launch()
        self.assertNotEqual(0, result.returncode)
        self.assertIn('Invalid archive signature', result.stderr + result.stdout)
        self.assertFalse(self.target.exists())
        self.assertFalse(self.trust.exists())

    def test_invalid_inner_signature_cannot_provision_key(self):
        self.signature.write_bytes(b'wrong')
        self.assertNotEqual(0, self.launch().returncode)
        self.assertFalse(self.target.exists())
        self.assertFalse(self.trust.exists())

    def test_wrong_existing_publisher_is_preserved(self):
        self.trust.write_text('other publisher')
        self.assertNotEqual(0, self.launch().returncode)
        self.assertEqual('other publisher', self.trust.read_text())
        self.assertFalse(self.target.exists())
