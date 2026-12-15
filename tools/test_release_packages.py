"""Offline release checks. No system service, broker or production key is used."""
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'installation'))
import update_installation as updater
import release_entry as entry


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.target = self.root / 'installed app'
        self.package = self.root / 'package'
        self.app = self.package / 'app'
        self.app.mkdir(parents=True)
        self.rid = 'linux-arm64'
        self.version(self.app, '1.4.0')
        (self.app / 'Cockpit.Web').touch()
        (self.package / 'PACKAGE-INFO.txt').write_text('HeishaMon Cockpit\nTarget: linux-arm64\nVersion: 1.4.0\n')

    def version(self, folder, version):
        (folder / 'Cockpit.Web.deps.json').write_text(json.dumps({
            'runtimeTarget': {'name': '.NETCoreApp,Version=v10.0/' + self.rid},
            'libraries': {'Cockpit.Web/' + version: {'type': 'project'}}}))

    def test_release_identity_and_legacy_migration(self):
        self.target.mkdir()
        self.version(self.target, '1.3.0')
        updater.check_release(self.package, self.rid, self.target)
        for version in ('1.4.0', '1.5.0', '1.4.0-preview'):
            self.version(self.target, version)
            with self.assertRaises(updater.UpdateError):
                updater.check_release(self.package, self.rid, self.target)
        (self.target / 'Cockpit.Web.deps.json').unlink()
        with self.assertRaises(updater.UpdateError):
            updater.check_release(self.package, self.rid, self.target)

    def test_mismatch_and_old_release(self):
        with self.assertRaises(updater.UpdateError):
            updater.check_release(self.package, 'linux-x64')
        self.version(self.app, '1.4.1')
        with self.assertRaises(updater.UpdateError):
            updater.check_release(self.package, self.rid)
        self.version(self.app, '1.3.0')
        (self.package / 'PACKAGE-INFO.txt').write_text('Target: linux-arm64\nVersion: 1.3.0\n')
        with self.assertRaises(updater.UpdateError):
            updater.check_release(self.package, self.rid)

    def test_existing_signer_never_replaced(self):
        trust = self.root / 'installed app.allowed-signers'
        trust.write_text('other key\n')
        with self.assertRaises(updater.UpdateError):
            entry.enroll(self.target, 'cockpit-release ssh-ed25519 test')
        self.assertEqual('other key\n', trust.read_text())

    def test_matching_key_comment_is_retained_and_extra_principals_refused(self):
        pin = self.root / "installed app.allowed-signers"
        signer = "cockpit-release ssh-ed25519 test"
        original = signer + " release operator"
        pin.write_text(original)
        entry.enroll(self.target, signer)
        self.assertEqual(original, pin.read_text())
        pin.write_text(original + "\n" + signer)
        with self.assertRaises(updater.UpdateError):
            entry.enroll(self.target, signer)

    def test_first_enrollment_is_idempotent(self):
        line = 'cockpit-release ssh-ed25519 test'
        entry.enroll(self.target, line)
        entry.enroll(self.target, line)
        self.assertEqual(line, (self.root / 'installed app.allowed-signers').read_text().strip())
