"""Run only from an authenticated release archive."""
import os
from pathlib import Path
import subprocess
import sys

from update_installation import UpdateError, check_release, no_links, verify_package


def enroll(target: Path, signer: str) -> None:
    pin = target.with_name(target.name + ".allowed-signers")
    target.parent.mkdir(parents=True, exist_ok=True)
    try:
        with pin.open("x", encoding="ascii") as output:
            output.write(signer + "\n")
    except FileExistsError:
        no_links(pin)
        lines = pin.read_text(encoding="utf-8").strip().splitlines() if pin.is_file() else []
        if len(lines) != 1 or lines[0].split()[:3] != signer.split():
            raise UpdateError("Publisher changed. Verify the fingerprint and approve the new key manually.")


def run(package: Path, runtime: str, target: Path, mode: str, signer: str) -> None:
    if target.is_symlink() or target == target.parent:
        raise UpdateError("Choose an ordinary installation directory.")
    if mode == "update":
        no_links(target)
    target = target.resolve()
    # Authenticate the inner manifest against the launcher's pin before persisting it.
    transient = package.parent / "validation"
    transient.with_suffix(".allowed-signers").write_text(signer + "\n", encoding="ascii")
    verify_package(transient, package)
    check_release(package, runtime, target if mode == "update" else None)
    windows = runtime == "win-x64"
    executable = "Cockpit.Web.exe" if windows else "Cockpit.Web"
    if not (package / "app" / executable).is_file():
        raise UpdateError("Missing executable.")
    if mode == "update" and not (target / executable).is_file():
        raise UpdateError("Not a Cockpit installation.")
    if mode == "install" and os.path.lexists(target):
        raise UpdateError("Installation directory already exists.")
    enroll(target, signer)
    if windows:
        shell = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
        script = "install.ps1" if mode == "install" else "update-windows.ps1"
        command = [str(shell), "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(package / script),
                   "-InstallDirectory", str(target)]
        if mode == "update":
            command.extend(["-PackageDirectory", str(package)])
    elif mode == "install":
        command = ["sh", str(package / "install.sh"), str(target)]
    else:
        command = [sys.executable, "-I", "-B", str(package / "update_installation.py"),
                   "--runtime", runtime, "--install-dir", str(target), "--package-directory", str(package)]
    subprocess.run(command, cwd=package, check=True)
