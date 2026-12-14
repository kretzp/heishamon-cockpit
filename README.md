# HeishaMon Cockpit

A self-hosted heat pump dashboard and control interface built on HeishaMon (https://github.com/heishamon/HeishaMon). **Requires HeishaMon and an MQTT broker.**
Thx to all Heishamon contributors for this peace of software.

This is an independent companion application for HeishaMon, with historical charts, role-based accounts and explicitly confirmed control actions. The repository name is `heishamon-cockpit`.

Windows x64, Linux x64 and Raspberry Pi ARM64 installation targets are available. See [compatibility](documentation/COMPATIBILITY.md) for tested systems and limitations, and [release notes](documentation/RELEASE-NOTES.md) for changes in each version.

## System model

The animated Aquarea system model shows the detected outdoor and indoor units,
hydraulic connections and live measurements. The screenshot below shows version
1.0.5 with MQTT measurements in the Nordic theme.

See the [System model guide](documentation/systemmodel.md) for configuration,
measurement handling and diagram limitations.

Inspired by [heatpump-hydraulic-card](https://github.com/Sturmi77/heatpump-hydraulic-card)
by [Sturmi77](https://github.com/Sturmi77).

![HeishaMon Cockpit 1.0.5 system model in the Nordic theme with MQTT readings and system status](documentation/images/system-model.png)

## Features

- Live measurements and connection status from HeishaMon MQTT topics.
- Dallas DS18B20 sensors appear in **Dallas-1-Wire** between Heating curve and Events once MQTT temperatures arrive. Each card shows its alias, full sensor address, two-decimal temperature and status; all statuses other than OK are red. Click a card for stored history and CSV export. Choose **Arrange tiles** to drag cards or move them with keyboard arrows/buttons, and select visible sensors to hide or restore cards. Order and visibility are saved per sensor address in the current browser; hiding a card does not stop history recording.
- SQLite measurement history, charts, daily energy views and CSV export.
- COP calculated from HeishaMon Extra power readings, with separate heating and hot-water history.
- Optional [external MQTT power measurements](documentation/alternative-power.md) for historical COP and daily electrical energy, including imported Shelly history.
- Optional [MQTT room and target temperatures](documentation/systemmodel.md#house-temperature-from-mqtt) with separate sources under Settings → Temperature data.
- In Overview → Arrange tiles, choose [visible upper and system-status cards](documentation/OVERVIEW.md). Outdoor pipe (TOP21), evaporator outlet (TOP53) and compressor discharge (TOP50) temperature cards start hidden. Flow / Target and Hot water / Target combine actual and target readings and open both curves together. Visibility and order are stored in the current browser; hidden cards continue recording history. Enable a card to open its measurement chart and CSV export.
- Administrator, reader and reader/writer accounts with hashed passwords and optional [30-day remembered sign-in](documentation/INSTALLATION.md#remembered-sign-in).
- Administrator settings for users, MQTT connection, HeishaMon topic base and control mode.
- Control activation and deactivation without an application restart, with separate confirmation for heat-pump commands.
- [Comfort / Efficiency heating regulation](documentation/HEATING-REGULATION.md): confirmed switching beside Quiet mode, current status in Overview and the system model, and its own operating-state history chart. Requires fresh TOP139 MQTT readings from HeishaMon's installer topic group.
- Optional [relay switching](documentation/RELAYS.md): two cards with direct manual toggles, receipt/retained metadata and on/off history diagrams; disabled by default.
- An integrated C# HTTP MCP server using the same application accounts and permissions.
- Interface languages: English, German, French, Spanish, Italian and Portuguese.

<img width="2556" height="1236" alt="image" src="https://github.com/user-attachments/assets/65136594-1df2-439f-91c3-987de839825d" />



## Requirements and supported targets

An existing HeishaMon installation and reachable MQTT broker are required for real measurements. Available readings depend on the device and firmware; missing data remains unknown. The application starts with a fresh database and does not require a Shelly meter or import previous measurements.

| Target | Download bootstrap | Existing checkout installer | Guide |
| --- | --- | --- | --- |
| Windows x64, 64-bit PowerShell | `installation/bootstrap-windows.ps1` | `installation/install-windows.ps1` | [Windows](documentation/WINDOWS-INSTALL.md) |
| Linux x64 | `installation/bootstrap-linux.sh` | `installation/install-linux.sh` | [Linux](documentation/LINUX-INSTALL.md) |
| Raspberry Pi with 64-bit ARM Linux | `installation/bootstrap-raspberry-pi.sh` | `installation/install-raspberry-pi.sh` | [Raspberry Pi](documentation/RASPBERRY-PI-INSTALL.md) |

The observed Raspberry Pi target runs Debian 12 ARM64; Raspberry Pi OS specifically has not yet been independently verified. The Pi installer rejects 32-bit systems. Windows ARM64 and macOS are not supported by these installers.

Source builds require internet access. The installers provide pinned Node.js and .NET build tools. Python 3.10+ with SSL is required for installation updates: Windows installs it with WinGet when needed; Linux and Pi use apt when available. See each guide for prerequisite details and failure handling.

## Install from source

### Method 1: Download, clone, build and install

Use a terminal as the account that will run the application. Install Git first; Linux and Raspberry Pi also need curl and working HTTPS certificates (`sudo apt-get install git curl ca-certificates` on Debian/Ubuntu). No existing source checkout is needed. Download the appropriate script, review it, then run it:

Windows x64, in 64-bit PowerShell:

```powershell
$bootstrap = Join-Path $HOME 'heishamon-bootstrap-windows.ps1'
Invoke-WebRequest -UseBasicParsing 'https://raw.githubusercontent.com/kretzp/heishamon-cockpit/master/installation/bootstrap-windows.ps1' -OutFile $bootstrap
# Review the downloaded file before running it.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $bootstrap
```

Linux x64/ARM64:

```sh
curl --fail --location --proto '=https' --tlsv1.2 \
  https://raw.githubusercontent.com/kretzp/heishamon-cockpit/master/installation/bootstrap-linux.sh \
  -o "$HOME/heishamon-bootstrap-linux.sh"
# Review the downloaded file before running it.
sh "$HOME/heishamon-bootstrap-linux.sh"
```

Raspberry Pi with a 64-bit ARM operating system:

```sh
curl --fail --location --proto '=https' --tlsv1.2 \
  https://raw.githubusercontent.com/kretzp/heishamon-cockpit/master/installation/bootstrap-raspberry-pi.sh \
  -o "$HOME/heishamon-bootstrap-raspberry-pi.sh"
# Review the downloaded file before running it.
sh "$HOME/heishamon-bootstrap-raspberry-pi.sh"
```

Each script clones the current `master` branch into a new source directory under your home, builds through the existing platform installer and starts interactive installation. It retains the clone and build artifacts and never overwrites an existing installation. Run it as your normal user; the Linux/Pi installer requests `sudo` for missing system prerequisites and, if selected, service registration. Windows uses a process-only execution policy; organizational restrictions still apply. The application remains stopped unless you explicitly choose service installation at the final prompt; choosing yes starts it and connects to MQTT. See the platform guides above for custom directories, setup prompts and startup.

### Method 2: Install from an existing source checkout

Open a source checkout or a supplied source snapshot. Use a terminal as the account that will run the application.

Windows:

```powershell
.\installation\install-windows.ps1
```

Linux:

```sh
sh installation/install-linux.sh
```

Raspberry Pi:

```sh
sh installation/install-raspberry-pi.sh
```

Each entry point builds a self-contained application package and runs its interactive setup. An existing installation directory is never overwritten. The setup asks for:

| Setting | Default |
| --- | --- |
| Initial administrator username and password | Enter during setup; password at least 12 characters |
| MQTT broker address | Enter during setup |
| MQTT broker port | `1883` |
| HeishaMon topic base | `panasonic_heat_pump` |
| MQTT TLS | `no` |
| Broker username and password | Enter if required by the broker |
| Web interface port | `5080` |
| Heat-pump control | Disabled; read-only |

Use the actual topic base configured in HeishaMon, without `/main/`, `/extra/`, wildcards or a trailing slash. Choose MQTT TLS and credentials to match the broker. Password entry is hidden. The application remains stopped unless you explicitly choose service installation at the final prompt; choosing yes starts it and connects to the broker.

Yes/no questions accept `yes`/`y` and `no`/`n` without regard to case. Enter defaults to no; invalid answers show a message and repeat the question.

For package-only installation and custom destinations, see [installation details](documentation/INSTALLATION.md).

## Update an existing installation

Run these commands on the computer where Cockpit is installed, from your source checkout. Choose **only the command block for your operating system**:

### Windows (PowerShell)

```powershell
git pull --ff-only
.\installation\update-windows.ps1
```

### Linux (x64 or ARM64, terminal)

```sh
git pull --ff-only
sh installation/update-linux.sh
```

### Raspberry Pi (64-bit Raspberry Pi OS / Linux ARM64, terminal or SSH)

```sh
git pull --ff-only
sh installation/update-raspberry-pi.sh
```

On Linux and Raspberry Pi, omitting the directory detects and prints the actual installation path from `heishamon-cockpit.service` before building. No default path is guessed. To check it yourself:

```sh
systemctl show heishamon-cockpit.service --property=WorkingDirectory --value
```

For a manual installation without a service, use the directory containing `Cockpit.Web` and `data/`. You can also supply a known absolute path explicitly (for example, if the command above prints `/home/openhabian/heishamon-cockpit`):

```sh
# Linux:
sh installation/update-linux.sh "/home/openhabian/heishamon-cockpit"
# Raspberry Pi:
sh installation/update-raspberry-pi.sh "/home/openhabian/heishamon-cockpit"
```

On Windows, omitting `-InstallDirectory` detects the installation directory from the registered `HeishaMonCockpit` service. Before building, the script checks the path, application files, read access and standard service configuration, and prints the detected path. It does not guess a default path. To inspect the service executable path yourself:

```powershell
Get-CimInstance Win32_Service -Filter "Name='HeishaMonCockpit'" | Select-Object -ExpandProperty PathName
```

To specify a path explicitly, pass the directory containing `HeishaMonCockpitService.exe` as `-InstallDirectory`. Without a service, this argument is required: use the directory containing `Cockpit.Web.exe` and `data/`, for example:

```powershell
.\installation\update-windows.ps1 -InstallDirectory "$env:LOCALAPPDATA\HeishaMonCockpit"
```

Replace that example with your actual installation directory. A registered service pointing elsewhere causes an abort.

 Stop a manually started application first. The updater builds the current checkout, preserves configuration and data, retains a complete backup and restarts an existing service only if it was running. If startup fails, it attempts to restore the previous installation and databases. See [update prerequisites, rollback and prepared packages](documentation/UPDATE.md).

## Start the application

Since **0.9.1**, installation ends with an optional **automatic service startup** prompt (default **no**). Choosing yes requests administrator/sudo access, registers a Windows service or Linux/Pi systemd service and **starts the application immediately, connecting to MQTT**. For an existing service, choose Abort (`a/A`), Delete and reinstall (`d/D`), or Start (`s/S`); invalid input repeats the question. Enter defaults to Abort. See [service management, logs and removal](documentation/SERVICE.md).

If the service was installed, it is already running; use the service commands instead of starting another instance. Otherwise start manually:

On Windows, from the default installation directory:

```powershell
Set-Location "$env:LOCALAPPDATA\HeishaMonCockpit"
.\Cockpit.Web.exe
```

On Linux and Pi:

```sh
cd "$HOME/.local/share/heishamon-cockpit"
./Cockpit.Web
```

If the installer selected the fallback `~/heishamon-cockpit`, or you supplied another directory, use that directory instead. Starting normally connects to the configured broker. Open `https://localhost:5080/`, or `https://<server-ip>:5080/` from another device, using the selected port. Sign in with the initial administrator account.

Installed instances use HTTPS, require login and listen on IPv4 interfaces. Firewall access must be configured separately. The self-signed certificate includes the machine's IPv4 addresses at installation time; verify its fingerprint before trusting it on a client. An address change may require a replacement certificate. Use `Ctrl+C` to stop a foreground instance.

For a local test without contacting the broker, start with `Source=simulator ./Cockpit.Web` on Linux/Pi, or set `$env:Source = 'simulator'` before starting the Windows executable. Remove that Windows environment variable with `Remove-Item Env:Source` when finished. Simulated readings are synthetic.

## Accounts and control

| Role | Permissions |
| --- | --- |
| Reader | Read application data |
| Reader + Writer | Read data and request enabled, individually confirmed device changes |
| Administrator | Manage users and application settings; request confirmed device changes |

Passwords use salted PBKDF2-SHA256 hashes. Account changes revoke existing sessions, and the last active administrator is protected. See [user accounts](documentation/USER-ACCOUNTS.md).

An administrator enables control under **Settings → Heat-pump control**. Enabling it does not itself send a device command. Disabling waits for an in-progress send; an already sent command cannot be recalled. The server applies role, freshness, operating-mode and command checks. MQTT acknowledgement or matching telemetry is not proof that the device executed a specific command.

The read-only **Device profile** display automatically identifies the heat pump from HeishaMon TOP92, including indoor/outdoor model names. Unknown models show the raw identifier; missing data never defaults to an L-series model. The former fixed model dropdown has been removed. Control can be enabled after selecting **Enable control**, completing the existing confirmation checkboxes and saving. Verify the installed device, firmware and configuration before use. Firmware compatibility is not detected automatically; some commands remain experimental. Read [control setup](documentation/CONTROL-SETUP.md) and [profile review](documentation/SUPPORTED-DEVICES.md).

## Relay switches

An administrator can enable **Settings → Enable Relay Switching** (German:
**Einstellungen → Relaisschaltung aktivieren**) and save. Two relay cards then
appear in **Overview → Anlagenstatus**. Writer/admin accounts can use the toggles
when device control is enabled; clicking the rest of a card opens its on/off
history. Toggle clicks send directly, without an extra confirmation dialog.
See [relay setup, operation and troubleshooting](documentation/RELAYS.md).

## COP and history

COP is thermal power divided by electrical power, using HeishaMon Extra readings. The overview shows the current eligible ratio. History uses stored valid intervals, separates heating and hot water, and offers 5-, 15- or 30-minute moving averages. Missing or invalid measurements and operating changes interrupt the series. No measurement-boundary confirmation is required.

These readings describe the HeishaMon measurement boundary and do not establish a certified whole-installation energy measurement or an annual performance factor. An empty history database needs time to accumulate usable intervals.

## Diagnostics — cycling, defrost and efficiency

In the development version, enable **Settings → Diagnostics → Show Diagnostics
tab**. This changes only the current browser. **Anlagencheck** groups cycling,
operating-data coverage, energy completeness and reported heater use, with
evidence, per-check status and matching history links. Missing evidence is not an
all-clear, and an active heater signal is not automatically a fault.
Sustained recorded operation without regular short runs can receive a positive
scoped verdict even without a completed regular run; recorded defrost pauses
are exempt, while gaps and inferred durations remain explicit.
**Takte & Abtauung** shows observed
compressor starts, separate defrost-related starts, runtime and short/critical
runs. Defrost starts remain real starts but do not trigger the short-cycle
assessment. **Effizienzanalyse** also offers a single-period outdoor profile:
fixed 2 °C daily-mean classes, separate meter configurations, energy/coverage
partitions and daily history links. Its measured ratios stay visible with
small-sample limitations; it creates no automatic efficiency alarm.
**Effizienzanalyse** shows separate heating and hot-water performance
factors, a combined balance including standby electricity, and measured energy
and coverage. **Warmwasser-Ladetagebuch** lists individual DHW charges with
temperatures, duration, energy, AZ and observed heater/sterilization evidence.
Partial charges and missing data remain explicit. All views share the same operating-mode assignment;
missing energy is never filled in.

Measured and derived runtimes are shown separately and included once. Unknown
blocks over five minutes are excluded as system outages with unknown runtime.
Durations use hh:mm:ss, with a mobile layout that fits without horizontal
scrolling. See [Diagnostics](documentation/DIAGNOSTICS.md) for thresholds,
assignment reasons, energy boundaries and limits. Existing live COP and device
controls are unchanged.

Under **About**, the acknowledgements list HeishaMon first, followed by
Wärmewacht. Thanks to **@n42net and all Wärmewacht contributors** for their open
methods and documentation.
[Original Wärmewacht project](https://github.com/waermewacht/integration) ·
[Interactive demo](https://waermewacht.github.io/integration/?lang=de)

## Upgrading to 1.4.0

Prepared update packages now require a signature and a separately trusted
signer. Before updating, see the [1.4.0 upgrade guide](documentation/RELEASE-1.4.0.md)
for local builds, session expiry and optional browser approval for MCP.

## History sampling and CSV export

Version **1.3.0** adds optional **Diagnostics (beta)**, energy balances and
temperature-standardized A/B comparisons. See the [1.3.0 release guide](documentation/RELEASE-1.3.0.md)
for interpretation limits, security fixes and upgrade compatibility.

From **1.2.3**, history recording intervals can be changed while keeping the same
database. The raw CSV limit is configurable up to **100,000,000** data rows
(default **100,000**) and takes effect immediately. See
[sampling periods, CSV limits and restart behavior](documentation/HISTORY-SAMPLING.md)
and the [1.2.3 release notes](documentation/RELEASE-NOTES.md).

Before updating to 1.2.3, stop Cockpit and create a database/installation backup.
The [backup examples](documentation/HISTORY-SAMPLING.md#back-up-before-updating-to-123)
cover Docker Desktop, Windows, Linux and Raspberry Pi, including shared data
directories. Startup automatically applies a database migration.

## MCP integration

Available from version **1.2.0**. See the [1.2.0 release notes](documentation/RELEASE-NOTES.md)
for MCP migration, chart customization and [quiet mode priority](documentation/QUIET-MODE-PRIORITY.md).

Detailed guides: [server setup and operation](documentation/MCP.md),
[Claude app](documentation/MCP-CLAUDE.md), [ChatGPT app](documentation/MCP-CHATGPT.md),
[tested Codex setup](documentation/MCP-CODEX.md), and
[architecture, migration and verification](documentation/MCP-DEVELOPMENT.md).
The app guides distinguish local desktop access from cloud connections and document
the required static OAuth client registration and current compatibility limits.

MCP is hosted by the C# backend at `https://<cockpit-host>:<port>/mcp`.
Both the server and write access are **off by default**. An administrator can enable
them separately under **Settings > MCP**. Both switches persist across restarts and
apply immediately. Switching off rejects subsequent calls and discards open drafts.
The UI displays a warning in the selected language: writes are used at the user's
own risk, with no liability accepted for resulting damage.

Register your MCP client's client ID and exact redirect URL in the same settings
panel. Connect using Streamable HTTP and OAuth authorization code with PKCE S256.
Sign in with an existing Cockpit account in the browser and explicitly consent to
the client's permissions: `cockpit.read`, optionally `cockpit.control` (writer/admin)
and `cockpit.settings` (admin). Clients needing reconnects may request `offline_access`.
Readers cannot write. Device control still requires the ordinary Cockpit control
release, and every concrete change requires preparation and human confirmation.
There are no user-management, relay or autonomous-control MCP tools.

For LAN access or a reverse proxy, set `Mcp:PublicUrl` in local configuration (or
`Mcp__PublicUrl` in the environment) to the canonical externally accessible HTTPS
origin, e.g. `https://cockpit.example:5080/`, **before starting the backend**. The
hostname, port, trusted certificate and proxy HTTPS forwarding must match. The
fallback is localhost; plain HTTP is permitted only for isolated loopback use.
No extra listener or firewall rule is created. See [MCP details](documentation/MCP.md).

The old Python MCP bridge and its stdio launcher are removed. Update existing client
configuration to the HTTP URL and OAuth registration; old environment credentials
and `COCKPIT_MCP_ALLOW_WRITES` no longer enable access. Python remains required by
installation/update tooling, not by MCP.

## Containers

For Docker or Podman installation, including Compose, persistent storage and
interactive HTTPS/account setup, see [container instructions](documentation/CONTAINERS.md).

## Development and verification

All project documentation must be written in English. See
[contribution guidelines](CONTRIBUTING.md#documentation-language).

The build pins are in `global.json`, `.node-version` and dependency lockfiles. With matching tools available:

After changing dependencies or restore/build settings, run
`node tools/refresh-lockfiles.mjs`. It regenerates ordinary solution locks and each
runtime lock from the actual self-contained publish, then proves all three publishes
and the solution restore in locked mode. Review and commit the affected locks with
the dependency change. Installation and CI builds continue to use locked restore.

```sh
dotnet test Cockpit.slnx
npm --prefix web ci
npm --prefix web run build
```

Use simulator or isolated loopback brokers for development tests. Do not issue test commands to a real heat pump. Tested systems and limitations are documented in [COMPATIBILITY.md](documentation/COMPATIBILITY.md).

The installers optionally register a service with automatic startup (default no). Certificate trust, firewall rules and backup jobs are not configured. Updates must preserve configuration and databases; rerunning the fresh-install script does not upgrade an existing destination. Backups are the operator's responsibility.

## License

Original project contributions are Copyright © 2026 Peter Kretz and licensed under the [Mozilla Public License 2.0](LICENSE). See [COPYRIGHT](COPYRIGHT). Third-party components retain their own licenses, including the [shadcn MIT notice](web/src/components/ui/LICENSE.md). See [third-party notices](THIRD-PARTY-NOTICES.md) for the collected texts and recorded owner confirmations.
