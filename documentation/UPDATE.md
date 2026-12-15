# Update an existing installation

Run as the installation owner. Back up the entire installation first. Stop any
manually launched instance. Leave a registered service in its current state.
A running service will restart and reconnect to MQTT. Setup, credentials and
control settings are preserved.

## Standard signed update

Run the familiar command from the installation directory. The launcher
uses the latest stable GitHub release for the local architecture. It requires
64-bit Python 3.10+ with HTTPS support and an OpenSSH client with
`ssh-keygen -Y verify`. No Git checkout or build tools are required.

| Platform | Command |
| --- | --- |
| Windows x64 PowerShell | `.\update-windows.ps1` |
| Linux x64 or ARM64 | `sh update-linux.sh` |
| Raspberry Pi ARM64 | `sh update-raspberry-pi.sh` |

Windows may ask for elevation to update a registered service. Follow
organizational PowerShell execution policies. If the application directory
is in use, run the launcher by absolute path from another directory.

## First update from a source installation

Obtain the latest standalone launcher using the download instructions for
[Windows](WINDOWS-INSTALL.md), [Linux](LINUX-INSTALL.md) or
[Raspberry Pi](RASPBERRY-PI-INSTALL.md). Review it before running. For an
existing installation use the update option, with the actual installation path.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$HOME\heishamon-bootstrap-windows.ps1" -Update -InstallDirectory "$env:LOCALAPPDATA\HeishaMonCockpit"
```

```sh
# Linux
sh "$HOME/heishamon-bootstrap-linux.sh" --update "$HOME/.local/share/heishamon-cockpit"
# Raspberry Pi
sh "$HOME/heishamon-bootstrap-raspberry-pi.sh" --update "$HOME/.local/share/heishamon-cockpit"
```

The current checkout's `installation/update-windows.ps1`, `installation/update-linux.sh`
and `installation/update-raspberry-pi.sh` also default to the signed package.
They retain service discovery when no directory is supplied. For a manual
installation pass `-InstallDirectory PATH` on Windows or the absolute path on Linux.
Scripts from older checkouts still behave as they did in that release.

## Trust and offline operation

The standalone launcher contains the publisher's **public** key. Verify the
launcher through a trusted channel and compare the key's SHA-256 fingerprint
independently before first use. A fingerprint displayed by an untrusted
download cannot authenticate that download.

```text
SHA256:xs1w6jrIDmoZVlrLQ+/PuHPltKF9tmMrSWvLd+ZQ+RI
```

After both signature checks, first installation or migration creates
`<installation-directory>.allowed-signers` beside the installation. Protect
this file and its parent from other users. A different signer stops the
process. To authorize a rotation, independently authenticate the replacement
launcher and key, back up the old pin, and explicitly replace the signer
entry with the verified `cockpit-release ssh-ed25519 PUBLIC_KEY` line.
Never import a key from the package. End users need no private key or signing passphrase.

For offline use download all three files for the target to a separate directory.
Replace `RID` with `win-x64`, `linux-x64` or `linux-arm64`.

- `heishamon-cockpit-RID.tar.gz`
- `heishamon-cockpit-RID.tar.gz.sig`
- `heishamon-cockpit-RID.tar.gz.manifest.sig`

Append `-Assets C:\packages` or `--assets /path/to/packages` to the standalone
or installed launcher. Do not extract the archive manually. Missing or
inconsistent files fail closed. Only stable versions from 1.4.0 onward are
accepted. Updates must be strictly newer than the installed version.

## Local development

For a separate unsigned development installation, run
`.\installation\update-windows.ps1 -FromSource -InstallDirectory PATH` or
`sh installation/update-linux.sh --from-source PATH` from a trusted checkout.
The Pi wrapper accepts the same flag. These commands build the checkout and
check a digest of the local build. They cannot replace an installation with
an enrolled signer using an unsigned package. See [release preparation](RELEASE-PACKAGES.md).

## What the update does

1. Download the latest stable archive and two signatures. Verify the archive before extraction, then validate the application manifest against the publisher key. A failed download or check stops the update.
2. Validate the package architecture, installed configuration and service target. Only a service registered for this exact installation is controlled.
3. Stop the service **only if it was running**. An occupied web port causes an abort; stop manual application processes yourself before updating.
4. While stopped, copy the installation into a private candidate directory. Preserve `data/`, all SQLite files/sidecars, accounts, MQTT encryption keys, HTTPS certificate, `appsettings.Local.json`, logs and service artifacts. Replace program files, removing obsolete DLLs and web assets from the candidate.
5. Move the original installation into a backup on the same filesystem, then move the prepared candidate into the original installation path.
6. Restart only an originally running service and poll loopback `/health/ready` for up to 45 seconds. Readiness requires the history recorder to have initialized successfully. A stopped service remains stopped, with its enabled/disabled state unchanged.

Restarting a running service opens the configured MQTT connection and uses its existing control settings. For the self-signed HTTPS certificate, the readiness probe skips certificate validation **only for the loopback request**, with HTTP proxies and redirects disabled. It does not change certificate trust for browsers or the application.

## Backup and rollback

The updater prints a directory such as:

```text
<installation-parent>/<installation-name>.update-<unique-id>/backup
```

It contains the entire previous installation and the stopped-state data snapshot. Backups contain credentials/key material and private measurements: keep them private. They are not deleted automatically. Sufficient disk space is needed for the candidate and retained backup, including the whole database history.

If file replacement or the new service's readiness check fails, the updater attempts to stop the new service, restore the previous files **and pre-update databases**, then restart the old service only if it was previously running. This also undoes data migrations performed by a failed new version. A failed-update tree is retained alongside the untouched backup for inspection.

If automatic recovery also fails, the updater reports its transaction directory and stops. Keep all backup/workspace files, stop any remaining service/process, restore the **complete backup** to the original installation path, and verify permissions before restarting. Do not mix old binaries with newly migrated databases. A power loss, forced process kill or a machine reboot during the directory swap can require this manual recovery. A leftover `<installation>.update.lock` must be inspected and removed only after confirming that no update is still running and that the installation has been restored consistently.

Automatic rollback applies during this update attempt. It is not a later downgrade mechanism: after a successful update has accepted new user data, restoring an old backup would discard those subsequent changes.

## Supported layouts and checks

The automatic workflow targets the standard installation layout, with databases and MQTT keys inside `data/`. Other database/key paths, storage/source/port environment overrides, environment-specific JSON profiles, flattened JSON keys such as `History:Path`, linked files/junctions and custom service commands, service environments or systemd drop-ins require a separately planned manual update. Both the installed and incoming base configuration are merged with the retained local configuration and checked before stopping anything. An update that changes effective storage or listener settings is refused.

After completion, open the configured web address, sign in, check the version, MQTT connection and recorded history. For services, also inspect `Get-Service HeishaMonCockpit` on Windows or `systemctl status heishamon-cockpit.service` and `journalctl` on Linux/Pi. A readiness check does not establish device compatibility or prove physical command execution.

Tests exercise native temporary file/permission operations on Windows and Linux, rollback after simulated data migrations, stopped/manual installations, package validation and the three entrypoints using isolated build/service stubs. Raspberry Pi architecture dispatch and ARM64 publishing are checked; hardware-specific service behavior still requires verification on the actual Pi. No test needs a real MQTT broker or heat pump.
