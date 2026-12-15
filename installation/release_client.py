"""Embedded verbatim in the standalone launchers by tools/render_bootstrap.py."""
from pathlib import Path
import os
import platform
import shutil
import subprocess
import sys
import tarfile
import tempfile
import urllib.request

SIGNER = "cockpit-release ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFfrQO1CE3sRO+HkA2ccrLXwCEhew9p5APozfrV2Rrwx"
BASE = "https://github.com/kretzp/heishamon-cockpit/releases/latest/download/"


def fetch(name, destination, local, limit):
    if local:
        source = (Path(local) / name).open("rb")
    else:
        source = urllib.request.urlopen(BASE + name, timeout=60)
    with source, destination.open("xb") as output:
        if not local and not source.geturl().startswith("https://"):
            raise ValueError("HTTPS required")
        while chunk := source.read(1024 * 1024):
            limit -= len(chunk)
            if limit < 0:
                raise ValueError("Release asset too large")
            output.write(chunk)


def stage(work, runtime, local):
    verifier = shutil.which("ssh-keygen")
    if not verifier:
        raise ValueError("Install the OpenSSH client with SSH signature support.")
    name = "heishamon-cockpit-" + runtime + ".tar.gz"
    archive = work / name
    trust = work / "publisher"
    trust.write_text(SIGNER + "\n", encoding="ascii")
    signature = work / "archive.sig"
    fetch(name + ".sig", signature, local, 8192)
    fetch(name, archive, local, 512 * 1024 * 1024)
    package = work / "payload"
    package.mkdir()
    with archive.open("rb") as stream:
        result = subprocess.run([verifier, "-Y", "verify", "-I", "cockpit-release", "-f", str(trust),
                                 "-n", "cockpit-package-v1", "-s", str(signature)],
                                stdin=stream, timeout=90)
        if result.returncode:
            raise ValueError("Invalid archive signature. Nothing installed.")
        stream.seek(0)
        # Extract regular files only, with identical rules on Python 3.10+.
        with tarfile.open(fileobj=stream, mode="r:gz") as tar:
            remaining = 2 * 1024**3
            for index, member in enumerate(tar):
                path = Path(member.name)
                remaining -= member.size
                if (index >= 30000 or remaining < 0 or path.anchor or ".." in path.parts
                        or "\\" in member.name or ":" in member.name
                        or any(p.endswith((" ", ".")) for p in path.parts)):
                    raise ValueError("Invalid archive path or size")
                if member.isdir():
                    continue
                if not member.isfile() or not path.parts:
                    raise ValueError("Only ordinary files are accepted")
                output = package / path
                output.parent.mkdir(parents=True, exist_ok=True)
                with tar.extractfile(member) as data, output.open("xb") as out:
                    shutil.copyfileobj(data, out)
    fetch(name + ".manifest.sig", package / "PACKAGE-INFO.sig", local, 8192)
    return package


def main():
    if sys.version_info < (3, 10) or sys.maxsize <= 2**32:
        raise ValueError("64-bit Python 3.10+ is required")
    mode, target, assets, kind = sys.argv[1:]
    arch = platform.machine().lower()
    runtime = {("Windows", "amd64"): "win-x64", ("Linux", "x86_64"): "linux-x64",
               ("Linux", "aarch64"): "linux-arm64", ("Linux", "arm64"): "linux-arm64"}.get(
                   (platform.system(), arch))
    if not runtime or (kind == "pi" and runtime != "linux-arm64"):
        raise ValueError("Unsupported operating system or architecture")
    if not Path(target).is_absolute() or mode not in ("install", "update"):
        raise ValueError("Supply an absolute installation directory")
    if mode == "install" and os.path.lexists(target):
        raise ValueError("Installation directory already exists")
    if mode == "update" and not (Path(target) / "data").is_dir():
        raise ValueError("Select an existing installation")
    print("Release:", runtime, "Publisher: SHA256:xs1w6jrIDmoZVlrLQ+/PuHPltKF9tmMrSWvLd+ZQ+RI", flush=True)
    with tempfile.TemporaryDirectory(prefix="cockpit-release-") as directory:
        package = stage(Path(directory), runtime, None if assets == "-" else assets)
        sys.path.insert(0, str(package))
        import release_entry
        release_entry.run(package, runtime, Path(target), mode, SIGNER)


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        sys.exit("Cockpit release failed: " + str(error))
