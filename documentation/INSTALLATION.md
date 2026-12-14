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
revocable session in the account database. It expires after seven days without
authenticated requests or after 30 days in total, including across restarts.
Background requests from an open dashboard count as activity. The server records
activity at most once per minute. Older sessions initially use their original
issue time on migration. Without the checkbox, sign-in lasts 30 minutes.
Signing out immediately revokes that device's session. Password or role changes
and disabling the account invalidate existing sessions.

Preserve the account database and its sibling **auth-keys** directory across
updates and backups. Docker's standard layout keeps both on the persistent
`/data` volume. The Linux key directory must be accessible only to its owner.
Existing sessions may require a new sign-in once when updating from versions
without this persistent authentication key directory. Passwords are not stored
in the browser; the database stores only hashes of the random session tokens.

## Optional hardening and operating limits

The default sign-in still works without a client certificate. Use the following
options only after testing recovery under the service account. Keep private keys
out of the repository, installer payload and data volume. For environment
variables, replace each configuration colon with a double underscore.

### Protect new Data Protection keys

Set both `KeyProtection:CertificatePem` and `KeyProtection:PrivateKeyPem` to
absolute paths. Use a dedicated matching RSA certificate and unencrypted PEM
private key (at least 2048 bits) readable only by the service account. Store
them separately from application data. Back up the private key separately under
encryption and limit access to the recovery operators. A missing, mismatched
or unreadable configured key prevents startup.

The setting wraps **new** keys for authentication and MQTT Data Protection.
It does not retroactively encrypt existing XML key files, change the MCP OAuth
certificate, or encrypt SQLite. Retain the existing key rings. Never delete
old keys to force a rotation. For existing systems protect the whole data volume
and its backups. Before changing the wrapping certificate, test an isolated
restore with the old private key, both key rings and the matching data. Do not
replace the certificate until all protected data has a tested migration path.
Do not start a restored copy against a live broker.

### Optional client certificates for direct HTTPS sign-in

Use this option only with Kestrel terminating TLS, `Access:LocalHttps` and
`Access:RequireLogin` enabled. The issuing CA and revocation information must
be available to the server. Give each user a separate client authentication
certificate and private key. Set `Access:ClientCertificatePins:<account>` to
the 64 hexadecimal digits of that certificate's SHA-256 fingerprint, using
the exact account spelling. Set `Access:RequireClientCertificate` to true only
after configuring every required account including a recovery administrator.
The configuration system treats keys case-insensitively, so such accounts
must be renamed or kept outside this mode.

A trusted TLS client certificate matching the account is then required in
addition to the password for browser login and cookie validation. No forwarded
certificate headers are accepted. Readiness checks need no certificate.
OAuth bearer clients continue to use their own grants. Revoke existing grants
separately when changing authentication policy. Preserve an offline recovery
copy of the prior configuration and verify login before closing the maintenance
window. Restart after configuration changes. For external HTTPS deployments
with a stable hostname and tested certificate renewal, `Access:EnableHsts`
enables the standard ASP.NET Core HSTS middleware. Leave it off for temporary
development hosts and deployments that must also support plain HTTP.

### Broker credentials and live sessions

When changing an MQTT host or port, or turning TLS off, remove stored
credentials or explicitly supply replacements. Changing only the topic base
does not require new credentials. Use TLS when transmitting credentials.
The login budget is five attempts per minute per address and per account.
Successful authentication clears that account's failed-attempt budget.
The telemetry hub admits 64 simultaneous connections, with eight per account
when authentication is required. Slow clients can reconnect after cancellation
of a pending send. The service uses a 750 ms send deadline for its one-second feed.

The command journal retains audit history on disk. A bounded working set keeps
recent commands, pending operations and recent send attempts available.
Historical IDs and replay keys are resolved from SQLite. The bounded live test
uses the complete journal to preserve its lifetime send budget. Monitor disk
usage and include the journal in offline backups. There is no automatic purge.

## Offline key migration and rotation

Stop the service and back up the entire installation and any existing certificate
keys separately. Use the same service identity and a private, access-controlled
parent directory. Run the application with `--export-protected-keys` once for
each ring (auth-keys and mqtt-secrets). Supply absolute paths via environment
variables `KeyExport__Source`, `KeyExport__Destination`,
`KeyExport__KeyProtection__CertificatePem` and
`KeyExport__KeyProtection__PrivateKeyPem`. Use a new destination each time.
For rotation keep the current KeyProtection settings active during export.

The command checks that exported keys decrypt with the new certificate. It leaves
the original directory untouched. Preserve all other files, including the OAuth
certificate and protected settings, when replacing just the key and revocation
XML files offline. Configure the new certificate and private key for both rings
before restarting. Test sign-in and settings in isolation. To roll back, restore
both original rings and the matching certificate configuration together.

## Audit retention

Keep the command journal intact for duplicate detection and command history.
Use `python tools/archive_journal.py SOURCE NEW_ARCHIVE` for a consistent SQLite
snapshot. Store archives on restricted, encrypted storage. Verify a restore before
retiring older copies. Do not truncate the active journal. Review disk usage and
backup retention monthly. Configure service log rotation separately, for example
30 days subject to local retention requirements. Restrict access to operators.
Keep credentials, cookies, request bodies and tokens out of log exports.
