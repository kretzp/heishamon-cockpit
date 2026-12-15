"""Transactional updates of a standard Cockpit installation; stdlib only."""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import socket
import ssl
import subprocess
import tempfile
import time
import urllib.request
import xml.etree.ElementTree as ET


class UpdateError(RuntimeError):
    pass


class OperationTimeout(UpdateError):
    pass


def run_bounded(args: list[str], timeout: float, **kwargs) -> subprocess.CompletedProcess:
    try:
        return subprocess.run(args, timeout=timeout, **kwargs)
    except subprocess.TimeoutExpired:
        raise OperationTimeout("Update operation timed out. Check service state before retrying.") from None


def command(args: list[str], timeout: float = 60) -> str:
    result = run_bounded(args, timeout, capture_output=True, text=True, check=False)
    if result.returncode:
        raise UpdateError(f"Command failed: {args[0]} (exit {result.returncode}).")
    return result.stdout.strip()


def powershell(script: str, target: Path, timeout: float = 60) -> str:
    # PowerShell 7 module paths cannot be reused by the Windows PowerShell 5 host.
    env = {key: value for key, value in os.environ.items() if key.lower() != "psmodulepath"}
    env["COCKPIT_UPDATE_TARGET"] = str(target)
    exe = str(Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe")
    result = run_bounded([exe, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
                             "$ErrorActionPreference='Stop'; Import-Module Microsoft.PowerShell.Security,Microsoft.PowerShell.Management,CimCmdlets; " + script],
                            timeout, env=env, capture_output=True, text=True, check=False)
    if result.returncode:
        raise UpdateError("Windows service/file operation failed; check permissions and service status.")
    return result.stdout.strip()


def resolve_linux_installation(directory: Path | None = None) -> Path:
    """Resolve an explicit target or the installed system service, without guessing."""
    if directory is None:
        if not shutil.which("systemctl"):
            raise UpdateError("No systemd service detected. Supply the absolute installation directory.")
        try:
            state = command(["systemctl", "show", "--property=LoadState", "--value", "heishamon-cockpit.service"])
            if state != "loaded":
                raise UpdateError("Service is not loaded.")
            value = command(["systemctl", "show", "--property=WorkingDirectory", "--value", "heishamon-cockpit.service"])
        except UpdateError as error:
            raise UpdateError("Cannot detect the installation from heishamon-cockpit.service. "
                              "Supply the absolute installation directory.") from error
        if not value:
            raise UpdateError("Service has no WorkingDirectory. Supply the absolute installation directory.")
        directory = Path(value)
    if not directory.is_absolute():
        raise UpdateError("Installation directory must be absolute.")
    try:
        if directory.is_symlink():
            raise UpdateError("Linked installation directories require a manual update: " + str(directory))
        directory = directory.resolve(strict=True)
        if not (directory / "Cockpit.Web").is_file() or not (directory / "data").is_dir():
            raise UpdateError("Not a Cockpit installation: " + str(directory))
        if not os.access(directory, os.R_OK | os.W_OK | os.X_OK) or not os.access(directory.parent, os.W_OK | os.X_OK):
            raise UpdateError("Installation and its parent must be accessible and writable: " + str(directory))
    except OSError as error:
        raise UpdateError("Cannot access installation directory: " + str(directory)
                          + ". Check the path and permissions; use the installing user.") from error
    return directory


class Service:
    """Control only the existing service belonging to the selected installation."""
    def __init__(self, target: Path) -> None:
        self.target = target
        self.exists = False
        self.running = False
        if os.name == "nt":
            text = powershell("$s=Get-CimInstance Win32_Service -Filter \"Name='HeishaMonCockpit'\"; "
                              "if($s){$s | Select-Object State,PathName | ConvertTo-Json -Compress}", target)
            if text:
                info = json.loads(text)
                wrapper = target / "HeishaMonCockpitService.exe"
                if info["PathName"].strip().strip('"').casefold() != str(wrapper).casefold():
                    raise UpdateError("Existing Windows service belongs to a different installation.")
                xml = ET.parse(target / "HeishaMonCockpitService.xml").getroot()
                if xml.findtext("executable") != r"%BASE%\Cockpit.Web.exe" or xml.findtext("workingdirectory") != "%BASE%" or xml.findall("env") or xml.findtext("arguments") or xml.findtext("startarguments"):
                    raise UpdateError("Custom WinSW paths/environment require a manual update.")
                if info["State"] not in ("Running", "Stopped"):
                    raise UpdateError("Wait until the existing service is fully running or stopped.")
                self.exists, self.running = True, info["State"] == "Running"
        elif shutil.which("systemctl"):
            try:
                state = command(["systemctl", "show", "--property=LoadState", "--value", "heishamon-cockpit.service"])
            except OperationTimeout:
                raise
            except UpdateError:
                if any((Path(base) / "heishamon-cockpit.service").exists() for base in
                       ("/etc/systemd/system", "/run/systemd/system", "/usr/lib/systemd/system", "/lib/systemd/system")):
                    raise
                return  # Manual installation on a host without a running systemd manager.
            if state != "not-found":
                if state != "loaded":
                    raise UpdateError("Repair the existing systemd service before updating.")
                directory = command(["systemctl", "show", "--property=WorkingDirectory", "--value", "heishamon-cockpit.service"])
                if Path(directory).resolve() != target:
                    raise UpdateError("Existing systemd service belongs to a different installation.")
                import pwd
                owner = command(["systemctl", "show", "--property=User", "--value", "heishamon-cockpit.service"])
                if owner not in (str(os.geteuid()), pwd.getpwuid(os.geteuid()).pw_name):
                    raise UpdateError("Service identity does not match the installing user.")
                for field in ("DropInPaths", "Environment", "EnvironmentFiles", "PassEnvironment", "RootDirectory", "RootImage", "ExecStartPre", "ExecStartPost"):
                    if command(["systemctl", "show", f"--property={field}", "--value", "heishamon-cockpit.service"]):
                        raise UpdateError("Custom service environment/overrides require a manual update.")
                executable = re.escape(str(target / "Cockpit.Web"))
                execution = command(["systemctl", "show", "--property=ExecStart", "--value", "heishamon-cockpit.service"])
                if not re.match(r"^\{ path=" + executable + r" ; argv\[\]=" + executable + r" ; ignore_errors=no ;", execution) or execution.count("{ path=") != 1:
                    raise UpdateError("Custom service command/arguments require a manual update.")
                active = command(["systemctl", "show", "--property=ActiveState", "--value", "heishamon-cockpit.service"])
                if active not in ("active", "inactive", "failed"):
                    raise UpdateError("Wait until the existing service is fully running or stopped.")
                self.exists, self.running = True, active == "active"

    def stop(self) -> None:
        if os.name == "nt":
            powershell("Stop-Service HeishaMonCockpit; "
                       "(Get-Service HeishaMonCockpit).WaitForStatus('Stopped',[TimeSpan]::FromSeconds(30))", self.target)
        else:
            command(["sudo", "systemctl", "stop", "heishamon-cockpit.service"])

    def start(self) -> None:
        if os.name == "nt":
            powershell("Start-Service HeishaMonCockpit; "
                       "(Get-Service HeishaMonCockpit).WaitForStatus('Running',[TimeSpan]::FromSeconds(30))", self.target)
        else:
            command(["sudo", "systemctl", "start", "heishamon-cockpit.service"])

    def active(self, timeout: float = 5) -> bool:
        if os.name == "nt":
            state = powershell("(Get-Service HeishaMonCockpit).Status.ToString()", self.target, timeout)
        else:
            state = command(["systemctl", "show", "--property=ActiveState", "--value", "heishamon-cockpit.service"], timeout)
        if state not in ("Running", "Stopped", "active", "inactive", "failed"):
            raise UpdateError("Service state is not stable.")
        return state in ("Running", "active")


def no_links(root: Path) -> None:
    for path in [root, *root.rglob("*")]:
        # Reparse points include Windows junctions, not just symbolic links.
        if path.is_symlink() or (getattr(path.lstat(), "st_file_attributes", 0) & 0x400):
            raise UpdateError("Linked files/junctions require a manual update: " + str(path))


def configuration(target: Path, base: Path | None = None) -> tuple[int, bool, tuple[Path, ...]]:
    # Environment-specific JSON is loaded by .NET before appsettings.Local.json.
    # Only the standard installer layout is covered by this backup contract.
    for directory in {target, (base or target / "appsettings.json").parent}:
        if any(path.name.casefold() not in ("appsettings.local.json", "appsettings.local.example.json")
               for path in directory.glob("appsettings.*.json")):
            raise UpdateError("Environment-specific configuration requires a manual update.")
    def merge(left: dict, right: dict) -> dict:
        if any(":" in key for key in (*left, *right)):
            raise UpdateError("Flattened configuration keys require a manual update.")
        result = {key.casefold(): value for key, value in left.items()}
        for key, value in right.items():
            key = key.casefold()
            result[key] = merge(result.get(key, {}), value) if isinstance(value, dict) else value
        return result
    config: dict = {}
    for path in (base or target / "appsettings.json", target / "appsettings.Local.json"):
        if path.exists():
            config = merge(config, json.loads(path.read_text(encoding="utf-8-sig")))
    source = config.get("source", "simulator")
    history = config.get("history", {}).get("path") or f"data/{source}.db"
    users = config.get("access", {}).get("databasepath") or str(Path(history).parent / "users.db")
    secrets = config.get("mqtt", {}).get("secretdirectory") or str(Path(users).parent / "mqtt-secrets")
    paths = tuple((Path(value) if Path(value).is_absolute() else target / value).resolve() for value in (history, users, secrets))
    if any(not path.is_relative_to(target) for path in paths):
        raise UpdateError("External data paths require a separately coordinated backup/update.")
    if any(not path.is_relative_to(target / "data") for path in paths):
        raise UpdateError("Data/key paths outside the installation's data directory require a manual update.")
    port = config.get("localport", 5080)
    if isinstance(port, bool) or not isinstance(port, int) or not 1024 <= port <= 65535:
        raise UpdateError("Invalid installation LocalPort.")
    return port, config.get("access", {}).get("localhttps", False), paths


def copy_acl(source: Path, destination: Path) -> None:
    import ctypes
    from ctypes import wintypes
    # Copy only the DACL with the native API; no ownership or audit privilege is needed.
    api = ctypes.WinDLL("advapi32", use_last_error=True)
    pointer = ctypes.c_void_p
    api.GetNamedSecurityInfoW.argtypes = [wintypes.LPWSTR, ctypes.c_int, wintypes.DWORD,
                                        pointer, pointer, pointer, pointer, pointer]
    api.SetNamedSecurityInfoW.argtypes = [wintypes.LPWSTR, ctypes.c_int, wintypes.DWORD,
                                        pointer, pointer, pointer, pointer]
    api.GetSecurityDescriptorControl.argtypes = [pointer, pointer, pointer]
    descriptor, dacl = pointer(), pointer()
    code = api.GetNamedSecurityInfoW(str(source), 1, 4, None, None, ctypes.byref(dacl), None, ctypes.byref(descriptor))
    if code:
        raise UpdateError(f"Could not read Windows permissions (error {code}).")
    try:
        control, revision = wintypes.WORD(), wintypes.DWORD()
        if not api.GetSecurityDescriptorControl(descriptor, ctypes.byref(control), ctypes.byref(revision)):
            raise UpdateError("Could not read Windows inheritance flags.")
        flags = 4 | (0x80000000 if control.value & 0x1000 else 0x20000000)
        code = api.SetNamedSecurityInfoW(str(destination), 1, flags, None, None, dacl, None)
        if code:
            raise UpdateError(f"Could not copy Windows permissions (error {code}).")
    finally:
        kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        kernel.LocalFree.argtypes = [pointer]
        kernel.LocalFree(descriptor)


def copy_tree(source: Path, destination: Path, preserve_acl: bool = False) -> None:
    if os.name == "nt":
        result = run_bounded(["robocopy.exe", str(source), str(destination), "/E",
                                 "/COPY:DATS" if preserve_acl else "/COPY:DAT",
                                 "/DCOPY:DAT", "/R:1", "/W:1", "/NFL", "/NDL", "/NJH", "/NJS"], 1800,
                                capture_output=True, check=False)
        if result.returncode >= 8:
            raise UpdateError("File copy failed; update was not completed.")
        if preserve_acl:
            copy_acl(source, destination)
    else:
        shutil.copytree(source, destination, dirs_exist_ok=True, copy_function=shutil.copy2)
        shutil.copystat(source, destination)


def port_free(port: int) -> None:
    with socket.socket() as probe:
        try:
            probe.bind(("127.0.0.1", port))
        except OSError as error:
            raise UpdateError("The web port is still in use. Stop any manual instance before updating.") from error


def wait_ready(port: int, https: bool, service: Service, timeout: float = 45) -> None:
    url = f"{'https' if https else 'http'}://127.0.0.1:{port}/health/ready"
    # The installer creates a self-signed certificate. This exception is loopback-only.
    context = ssl._create_unverified_context() if https else None
    class NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, req, fp, code, msg, headers, newurl):
            return None
    handlers = [urllib.request.ProxyHandler({}), NoRedirect()]
    if https:
        handlers.append(urllib.request.HTTPSHandler(context=context))
    opener = urllib.request.build_opener(*handlers)
    deadline = time.monotonic() + timeout
    while (remaining := deadline - time.monotonic()) > 0:
        try:
            with opener.open(url, timeout=min(2, remaining)) as response:
                if (json.load(response).get("status") == "ready" and (remaining := deadline - time.monotonic()) > 0
                        and service.active(min(5, remaining)) and time.monotonic() < deadline):
                    return
        except (OSError, ValueError):
            pass
        time.sleep(max(0, min(1, deadline - time.monotonic())))
    raise UpdateError("Updated application did not become ready; restoring the backup.")


def file_hash(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def package_manifest(package: Path) -> bytes:
    no_links(package)
    paths = [package / "PACKAGE-INFO.txt"]
    paths.extend(p for p in (package / "app").rglob("*") if p.is_file())
    entries = {p.relative_to(package).as_posix(): file_hash(p) for p in paths}
    return json.dumps(entries, sort_keys=True, separators=(",", ":")).encode("ascii")


def app_version(directory: Path, runtime: str) -> tuple[int, int, int]:
    try:
        deps = json.loads((directory / "Cockpit.Web.deps.json").read_bytes())
        name = deps["runtimeTarget"]["name"]
        versions = [key.split("/", 1)[1] for key in deps["libraries"] if key.startswith("Cockpit.Web/")]
        if not name.endswith("/" + runtime) or len(versions) != 1 or not re.fullmatch(r"[0-9]+[.][0-9]+[.][0-9]+", versions[0]):
            raise ValueError()
        major, minor, patch = map(int, versions[0].split("."))
        return major, minor, patch
    except (OSError, KeyError, TypeError, AttributeError, ValueError) as error:
        raise UpdateError("Cannot verify Cockpit version and architecture. Check Cockpit.Web.deps.json.") from error


def check_release(package: Path, runtime: str, installed: Path | None = None) -> None:
    version = app_version(package / "app", runtime)
    text = ".".join(map(str, version))
    metadata = (package / "PACKAGE-INFO.txt").read_text(encoding="utf-8").splitlines()
    if version < (1, 4, 0) or f"Version: {text}" not in metadata or f"Target: {runtime}" not in metadata:
        raise UpdateError("Release version or architecture mismatch.")
    if installed is not None and version <= app_version(installed, runtime):
        raise UpdateError("Already up to date or package is older. Installation unchanged.")


def verify_package(target: Path, package: Path, local_digest: str | None = None) -> bytes:
    # The administrator controls the trust anchor independently of the payload.
    trust = target.with_name(target.name + ".allowed-signers")
    signature = package / "PACKAGE-INFO.sig"
    if local_digest and not os.path.lexists(trust) and not os.path.lexists(signature):
        manifest = package_manifest(package)
        if hashlib.sha256(manifest).hexdigest() != local_digest:
            raise UpdateError("Local build changed after packaging.")
        return manifest
    if (trust.is_symlink() or not trust.is_file() or trust.is_relative_to(package)
            or not signature.is_file()):
        raise UpdateError("A trusted signer file and package signature are required.")
    manifest = package_manifest(package)
    verifier = shutil.which("ssh-keygen")
    if not verifier or Path(verifier).resolve().is_relative_to(package):
        raise UpdateError("Install a trusted OpenSSH verifier.")
    result = run_bounded([verifier, "-Y", "verify", "-f", str(trust), "-I", "cockpit-release",
                          "-n", "cockpit-package-v1", "-s", str(signature)],
                         30, input=manifest, capture_output=True, check=False)
    if result.returncode:
        raise UpdateError("Invalid package signature.")
    return manifest


def update(target: Path, package: Path, runtime: str, service: Service | None = None,
           health=wait_ready, check_port=port_free, *, local_digest: str | None = None) -> Path:
    if not target.is_absolute() or not package.is_absolute():
        raise UpdateError("Installation and package directories must be absolute paths.")
    if target.is_symlink() or package.is_symlink():
        raise UpdateError("Use real installation/package directories, not links.")
    target, package = target.resolve(), package.resolve()
    executable = "Cockpit.Web.exe" if runtime == "win-x64" else "Cockpit.Web"
    if target == target.parent or not (target / executable).is_file() or not (target / "data").is_dir():
        raise UpdateError("Select an existing standard Cockpit installation.")
    if os.name != "nt" and target.stat().st_uid != os.geteuid():
        raise UpdateError("Run the updater as the installation owner, not with sudo.")
    no_links(target)
    no_links(package)
    if package.is_relative_to(target) or target.is_relative_to(package):
        raise UpdateError("Installation and package directories must not overlap.")
    verified = verify_package(target, package, local_digest)
    payload = package / "app"
    signed = not local_digest or (package / "PACKAGE-INFO.sig").is_file()
    if f"Target: {runtime}" not in (package / "PACKAGE-INFO.txt").read_text(encoding="utf-8").splitlines() or not (payload / executable).is_file():
        raise UpdateError("Package architecture or application payload does not match.")
    protected = {"data", "logs", "appsettings.Local.json", "HeishaMonCockpitService.exe", "HeishaMonCockpitService.xml"}
    if any((payload / name).exists() for name in protected):
        raise UpdateError("Package unexpectedly contains installation-specific data/configuration.")
    override_keys = {"history__path", "access__databasepath", "mqtt__secretdirectory", "source", "localport", "access__localhttps"}
    if any(key.casefold().replace(":", "__") in override_keys for key in os.environ):
        raise UpdateError("Clear storage/source/port environment overrides before updating.")
    port, https, paths = configuration(target)
    incoming_base = payload / "appsettings.json"
    if configuration(target, incoming_base) != (port, https, paths):
        raise UpdateError("Package changes effective storage or listener settings; a manual migration is required.")
    service = service or Service(target)
    lock = target.with_name(target.name + ".update.lock")
    try:
        descriptor = os.open(lock, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
    except FileExistsError as error:
        raise UpdateError("Another update is active, or a previous update lock needs inspection.") from error
    try:
        if signed:
            check_release(package, runtime, target)
        transaction = Path(tempfile.mkdtemp(prefix=target.name + ".update-", dir=target.parent))
        if os.name == "nt":
            copy_acl(target, transaction)
    except BaseException:
        os.close(descriptor)
        lock.unlink()
        raise
    candidate, backup = transaction / "candidate", transaction / "backup"
    stopped = False
    swapped = False
    try:
        if service.running:
            service.stop()
            if service.active():
                raise UpdateError("Service is still running.")
            stopped = True
        check_port(port)
        copy_tree(target, candidate, preserve_acl=True)
        # Remove obsolete program content only inside the private candidate tree.
        obsolete_bridge = candidate / "cockpit_mcp.py"
        if obsolete_bridge.is_file():
            obsolete_bridge.unlink()
        for name in ("wwwroot", "runtimes", "third-party"):
            path = candidate / name
            if path.exists():
                shutil.rmtree(path)
        for path in candidate.iterdir():
            if path.is_file() and (path.suffix in (".dll", ".pdb") or path.name.endswith((".deps.json", ".runtimeconfig.json"))):
                path.unlink()
        # Only copy paths from the verified manifest. Never overlay a new,
        # unlisted file that appears after the initial verification.
        for name in json.loads(verified):
            if name.startswith("app/"):
                destination = candidate / name[4:]
                destination.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(package / name, destination)
                if os.name != "nt":
                    destination.chmod(0o600)
        # Keep installer-owner permissions on the candidate root after overlay.
        if os.name != "nt":
            shutil.copystat(target, candidate)
            (candidate / executable).chmod((candidate / executable).stat().st_mode | 0o100)
        no_links(candidate)
        if package_manifest(package) != verified:
            raise UpdateError("Signed package changed during installation.")
        for name, digest in json.loads(verified).items():
            if name.startswith("app/") and file_hash(candidate / name[4:]) != digest:
                raise UpdateError("Installed file differs from verified package.")
        target.rename(backup)
        try:
            candidate.rename(target)
        except BaseException:
            backup.rename(target)
            raise
        swapped = True
        if service.running:
            service.start()
            health(port, https, service)
        print(f"Update complete. Previous installation and data: {backup}")
        if not service.running:
            print("The application was stopped before the update and remains stopped.")
        return backup
    except BaseException as error:
        if swapped:
            try:
                if service.running:
                    service.stop()
                    if service.active():
                        raise UpdateError("Service is still running.")
                target.rename(transaction / "failed-update")
                # Restore a copy so the original backup stays untouched for inspection.
                copy_tree(backup, target, preserve_acl=True)
                if service.running:
                    service.start()
                    health(port, https, service)
            except BaseException as rollback_error:
                raise UpdateError(f"Update and recovery failed. Preserve {transaction}; restore manually before starting. {rollback_error}") from error
        elif stopped:
            service.start()
        elif service.running:
            raise UpdateError("Installation unchanged. Service stop could not be verified. "
                              "Check its state manually and restart if stopped.") from error
        raise UpdateError(f"Update failed; previous installation restored/preserved. Backup/workspace: {transaction}. {error}") from error
    finally:
        os.close(descriptor)
        lock.unlink()


def main() -> int:
    import signal
    def interrupted(signum: int, frame: object) -> None:
        raise UpdateError("Update interrupted; attempting recovery.")
    signal.signal(signal.SIGTERM, interrupted)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--install-dir", type=Path)
    parser.add_argument("--resolve-install-dir", action="store_true")
    parser.add_argument("--package-directory", type=Path)
    parser.add_argument("--print-manifest", type=Path)
    parser.add_argument("--build-digest", type=Path)
    parser.add_argument("--local-digest", help=argparse.SUPPRESS)

    parser.add_argument("--runtime", choices=("win-x64", "linux-x64", "linux-arm64"))
    parser.add_argument("--result-file", type=Path)
    args = parser.parse_args()
    if args.build_digest:
        print(hashlib.sha256(package_manifest(args.build_digest)).hexdigest())
        return 0
    if args.print_manifest:
        import sys
        sys.stdout.buffer.write(package_manifest(args.print_manifest))
        return 0
    if args.resolve_install_dir:
        try:
            print(resolve_linux_installation(args.install_dir))
            return 0
        except UpdateError as error:
            import sys
            print(str(error), file=sys.stderr)
            return 1
    if args.install_dir is None or args.package_directory is None or args.runtime is None:
        parser.error("--install-dir, --package-directory and --runtime are required for an update")
    try:
        backup = update(args.install_dir, args.package_directory, args.runtime, local_digest=args.local_digest)
        result, code = {"ok": True, "backup": str(backup)}, 0
    except Exception as error:
        result, code = {"ok": False, "message": str(error)}, 1
        print(str(error))
    if args.result_file:
        try:
            args.result_file.write_text(json.dumps(result), encoding="utf-8")
        except OSError:
            print("Could not save the result file; inspect the update output/workspace.")
    return code


if __name__ == "__main__":
    raise SystemExit(main())
