# Build and installation

Use the platform guide for a complete source build and interactive installation:

- [Windows x64](WINDOWS-INSTALL.md)
- [Linux x64](LINUX-INSTALL.md)
- [Raspberry Pi ARM64](RASPBERRY-PI-INSTALL.md)

## Download and install current source

The first method in each platform guide downloads a standalone bootstrap script: `installation/bootstrap-windows.ps1`, `installation/bootstrap-linux.sh` or `installation/bootstrap-raspberry-pi.sh`. It clones the current GitHub `master` branch into a fresh directory, then uses the existing source installer to build the package and run interactive setup. Git is required before starting. No existing checkout or installation is overwritten, and the application is started separately unless service installation is explicitly selected. The guides also retain installation from an existing checkout as Method 2.

## Update an existing installation

Use `installation/update-windows.ps1`, `installation/update-linux.sh` or `installation/update-raspberry-pi.sh` after updating the source checkout with `git pull --ff-only`. Pass the existing installation directory. The updater builds the current source, preserves settings and data, retains a backup and preserves the service's startup state. See [platform commands, prerequisites and rollback](UPDATE.md).

## Package build

The build restores locked dependencies, compiles the frontend, publishes a self-contained .NET application and produces a tar.gz archive. Supported runtime identifiers are win-x64, linux-x64 and linux-arm64.

On Windows, run packaging/build.ps1 -Runtime win-x64 from the project root. On Linux, run sh packaging/build.sh linux-x64; use linux-arm64 for ARM64. The build bootstraps the pinned Node.js and .NET SDK versions into .cache/build-tools. NuGet caches default to .cache/nuget; explicit cache environment variables are respected. An existing output archive is not overwritten.

## Install a package

Extract the archive on the matching target. Run install.ps1 on Windows or sh install.sh on Linux from the extracted package. Their source files live in installation/. Supply a new absolute installation directory if needed. Existing destinations are never overwritten. Run as the account that will run the application.

Setup asks for the administrator, MQTT address and credentials, port (1883), TLS choice (no), HeishaMon topic base (panasonic_heat_pump), web port (5080) and control opt-in (no). Password input is hidden. Setup creates fresh SQLite accounts, encrypted broker settings and a self-signed HTTPS certificate. It starts the application and connects to the broker only if service installation is explicitly selected at the final prompt. Failed setup preserves the destination for inspection.

All yes/no questions accept `yes`/`y` and `no`/`n`, case-insensitively and with surrounding whitespace ignored (`ja`/`j` and `nein` are also accepted). Enter keeps the default **no**. An invalid answer produces a message and repeats the same question until a valid answer is given. Declining a control confirmation completes installation read-only; an ended input stream cancels setup and does not imply consent. Anonymous MQTT control requires a separate explicit security-risk acceptance in addition to the device and conflicting-controller confirmations. Without that acceptance, installation completes read-only.

## Repeat configuration without rebuilding

For an unfinished initial setup, change to the installation directory and run `./Cockpit.Web --setup-installation` on Linux/Pi or `.\Cockpit.Web.exe --setup-installation` on Windows. This uses the existing binary and does not connect to MQTT. It refuses to overwrite existing accounts or configuration. After successful setup, use the web interface Settings for MQTT and control changes. See [Linux retry details and older-version workaround](LINUX-INSTALL.md#repeat-configuration-without-rebuilding), including how to repeat package installation without rebuilding.

## Prerequisites and operation

Version **0.9.1** adds a final optional service prompt, default **no**, to all installation routes. With yes, automatic startup is registered and the application starts immediately and connects to MQTT. Windows uses checksum-pinned WinSW as LocalService; Linux/Pi use a systemd system service under the installing user's UID/GID. For an existing service, choose Abort (`a/A`), Delete and reinstall (`d/D`), or Start (`s/S`); invalid input repeats the question. Enter defaults to Abort. See [service commands, logs, removal and verification scope](SERVICE.md).

The source installers verify Python 3.10+ with SSL for installation updates. Windows installs missing Python with WinGet for the current user; Linux and Pi use apt where available. Extracted package installers do not install Python or native system prerequisites. Configure the MCP client separately.

MCP runs in the C# backend and defaults off. Administrators enable the server and,
separately, writing under Settings > MCP; both choices persist across restarts.
See [MCP configuration](MCP.md), [Claude app setup](MCP-CLAUDE.md) and
[ChatGPT app setup](MCP-CHATGPT.md). Cloud connectors need an appropriate reachable
HTTPS endpoint; the installer's self-signed local certificate does not by itself
establish cloud trust.

Installed HTTPS instances listen on IPv4 interfaces and require login. The certificate includes current IPv4 addresses at setup time; verify its fingerprint on each client. Changed addresses can require a replacement certificate. Firewall rules and certificate trust are configured separately.

Configuration and databases reside in the installation's data directory by default. Preserve the entire data directory, including encryption keys, when managing updates or backups. The fresh-install scripts do not upgrade existing installations. Service installation with automatic startup is optional (default no); backup jobs are not created. See [compatibility](COMPATIBILITY.md) for the tested target scope.

## Remembered sign-in

The sign-in form offers **Stay signed in on this device for 30 days**, unchecked
by default. Selecting it creates a persistent, protected HTTP-only cookie and a
revocable session in the account database. The session expires after a fixed
30 days, including across browser and application restarts; activity does not
extend it. Without the checkbox, sign-in retains its existing 30-minute lifetime.
Signing out immediately revokes that device's session. Password or role changes
and disabling the account invalidate existing sessions.

Preserve the account database and its sibling **auth-keys** directory across
updates and backups. Docker's standard layout keeps both on the persistent
`/data` volume. The Linux key directory must be accessible only to its owner.
Existing sessions may require a new sign-in once when updating from versions
without this persistent authentication key directory. Passwords are not stored
in the browser; the database stores only hashes of the random session tokens.
