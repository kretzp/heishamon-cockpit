# Windows installation

Use Windows x64 and a 64-bit PowerShell terminal. Windows ARM64 is not supported by this installer. Internet access, working HTTPS certificate trust and Windows `tar.exe` are required. Run as the account that will run the application.

## Method 1: Install the signed package

Use a 64-bit PowerShell terminal. Install the Windows OpenSSH Client with SSH
signature support. The launcher can install Python 3.10+ via WinGet.

```powershell
$bootstrap = Join-Path $HOME 'heishamon-bootstrap-windows.ps1'
Invoke-WebRequest -UseBasicParsing 'https://raw.githubusercontent.com/kretzp/heishamon-cockpit/master/installation/bootstrap-windows.ps1' -OutFile $bootstrap
# Review the script and verify the publisher key before running.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $bootstrap
```

The default destination is `$env:LOCALAPPDATA\HeishaMonCockpit`. To choose another
new directory, append `-InstallDirectory "$env:LOCALAPPDATA\HeishaMonCockpit"` with the desired path. An existing installation
is never overwritten. See [trust and offline installation](UPDATE.md).

## Method 2: Install from an existing checkout

Run `.\installation\install-windows.ps1` in the checkout to install the same stable package.
To compile the checkout instead, use `.\installation\install-source-windows.ps1`.
See [build prerequisites](INSTALLATION.md#developer-builds).

## Setup prompts

Yes/no questions accept `yes`/`y` and `no`/`n` regardless of case; Enter defaults to no. Invalid answers display a message and repeat the same question.

Enter a new administrator username and password of at least 12 characters. Enter the MQTT broker address, port (default `1883`), HeishaMon topic base (default `panasonic_heat_pump`), TLS choice (default `no`) and optional broker credentials. The topic base must not include `/main/`, `/extra/`, wildcards or a trailing slash. Password input is hidden.

Choose the web interface port (default `5080`) and whether to allow control (default `no`, read-only). Control requires MQTT credentials and the device, installation and other-controller confirmations. Setup creates an empty SQLite account database and a self-signed HTTPS certificate. It restricts the installation directory to the installing account. Failed setup preserves the directory for inspection; use a new destination for another attempt.

## Optional service installation

The final prompt asks whether to install a service with automatic startup; **Enter means no**. Choosing yes requests UAC elevation, downloads and verifies WinSW v2.12.0, installs **HeishaMonCockpit** as **LocalService** and starts it immediately, opening the MQTT connection. For an existing service, choose Abort (`a/A`), Delete and reinstall (`d/D`), or Start (`s/S`); invalid input repeats the question. Enter defaults to Abort. Failure leaves the application available for manual startup. See [service setup and diagnostics](SERVICE.md) for the pinned checksum, permissions, rotated log files and removal steps.

In elevated PowerShell: `Get-Service HeishaMonCockpit`, `Start-Service HeishaMonCockpit` or `Stop-Service HeishaMonCockpit`. Logs are in `<installation>\logs`; remove the service with `HeishaMonCockpitService.exe stop` followed by `HeishaMonCockpitService.exe uninstall` from the installation directory, in an elevated terminal. Application files and data are preserved.

## Update an existing installation

Run `.\update-windows.ps1` inside the installed application directory.
For older installations follow [the migration steps](UPDATE.md).
Stop manual instances first. Updating a running service restarts it and reconnects to MQTT.

## Start and check

If service installation was selected, the application is already running. Use the service commands below instead of starting a second instance. Otherwise start it manually:

```powershell
Set-Location "$env:LOCALAPPDATA\HeishaMonCockpit"
.\Cockpit.Web.exe
```

Use your selected directory if different. Starting the application connects to the configured broker. Open `https://localhost:5080/` on the Windows computer, or `https://<windows-ip>:5080/` from another device, using your chosen port. Sign in with the administrator account. Stop the application with `Ctrl+C`.

The application listens on all IPv4 interfaces and requires HTTPS and login. Windows Firewall must allow the selected port for the intended clients; firewall rules are not installed automatically. The self-signed certificate includes the computer's IPv4 addresses at setup time. Verify its fingerprint through a trusted channel before trusting it on another device. Changed addresses can require a replacement certificate.

To start without contacting the configured broker:

```powershell
$env:Source = 'simulator'
.\Cockpit.Web.exe
Remove-Item Env:Source
```

Simulator values are synthetic. Review [CONTROL-SETUP.md](CONTROL-SETUP.md) and [SUPPORTED-DEVICES.md](SUPPORTED-DEVICES.md) before enabling physical control. Windows service installation and automatic startup are optional (default no). Certificate trust, firewall rules and backup jobs are not configured. The source installer checks for Python 3.10+ with SSL and the required standard-library modules. If missing, it installs Python 3.14 for the current user using winget and verifies it. Windows App Installer (winget) is required for automatic installation. Existing compatible Python installations are reused. The interpreter is retained for installation updates. MCP runs in the C# backend and is disabled by default; configure it under Settings > MCP.
