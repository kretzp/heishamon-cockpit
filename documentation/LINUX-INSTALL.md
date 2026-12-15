# Linux installation

## Method 1: Install the signed package

Use the account that will run Cockpit. On Debian or Ubuntu, install the
prerequisites, then download the launcher.

```sh
sudo apt-get install python3 openssh-client curl ca-certificates
curl --fail --location --proto '=https' --tlsv1.2 https://raw.githubusercontent.com/kretzp/heishamon-cockpit/master/installation/bootstrap-linux.sh -o "$HOME/heishamon-bootstrap-linux.sh"
# Review the script and verify the publisher key before running.
sh "$HOME/heishamon-bootstrap-linux.sh"
```

The default destination is `$HOME/.local/share/heishamon-cockpit`. To choose another
new directory, append `"$HOME/.local/share/heishamon-cockpit"` with the desired path. An existing installation
is never overwritten. See [trust and offline installation](UPDATE.md).

## Method 2: Install from an existing checkout

Run `sh installation/install-linux.sh` in the checkout to install the same stable package.
To compile the checkout instead, use `sh installation/install-source-linux.sh`.
See [build prerequisites](INSTALLATION.md#developer-builds).

## Repeat configuration without rebuilding

If initial setup failed before saving accounts or configuration (including the older installer's "Control requires MQTT credentials" error), rerun only the configuration wizard from the installation directory:

```sh
cd "$HOME/.local/share/heishamon-cockpit"
./Cockpit.Web --setup-installation
```

Use your actual installation directory if different. This uses the already built application, does not build again and does not connect to MQTT. On older versions, answer **no to "Allow heat-pump control?"** when using anonymous MQTT; declining a later confirmation cancels setup on those versions.

The wizard refuses to overwrite existing accounts or configuration. After successful installation, change MQTT and control settings in the web interface; do not delete existing settings or accounts to rerun setup. A configuration-only retry does not resume the package installer's optional service stage. To repeat the complete package installation without rebuilding, run the retained `artifacts/build.<id>/extracted/install.sh` from the source checkout with a new absolute destination.

## Setup prompts

Yes/no questions accept `yes`/`y` and `no`/`n` regardless of case; Enter defaults to no. Invalid answers display a message and repeat the same question.

Enter a new administrator name and password (at least 12 characters). Then enter the real MQTT broker host, port (default `1883`), HeishaMon topic base (default `panasonic_heat_pump`), TLS choice (default `no`), and, if applicable, broker username and password. Enter the topic base without `/main/`, `/extra/`, a trailing slash or wildcards. Passwords are entered without echo. Select the web interface port (default `5080`) and whether to allow heat-pump control (default `no`). The application remains stopped unless service installation is explicitly selected at the final prompt; choosing yes starts it and connects to MQTT.

The installer creates an empty SQLite account database, broker configuration and a self-signed local HTTPS certificate. No previous measurements or accounts are imported. The initial MQTT mode is read-only unless control is explicitly enabled and all required confirmations are supplied during setup. Declining a control confirmation continues setup read-only.

With an empty MQTT username, setup asks:

> Your MQTT broker allows anonymous access. Anyone who can reach it may be able to read data and send heat-pump commands. Do you accept these security risks and enable heat-pump control at your own risk? (yes/y/no/n) [no]:

Answering `yes`/`y` permits anonymous control only after confirming the device profile and checking other controllers. Answering `no`/`n` or pressing Enter completes installation read-only. Anonymous-risk consent is saved explicitly for this broker configuration. Setup does not verify whether the broker actually accepts anonymous access. The web control settings require credentials when enabling control there; anonymous consent is available during initial setup.

## Optional service installation

At the final automatic-service prompt, **Enter means no**. Choosing yes uses `sudo` to install **heishamon-cockpit.service**, enables it at boot and starts it immediately, opening the MQTT connection. A running systemd system manager is required. Run setup as the normal application user; the service keeps that user's UID/GID. For an existing service, choose Abort (`a/A`), Delete and reinstall (`d/D`), or Start (`s/S`); invalid input repeats the question. Enter defaults to Abort. Failure preserves the application for manual startup.

Use `systemctl status heishamon-cockpit.service`, `sudo systemctl start heishamon-cockpit.service`, `sudo systemctl stop heishamon-cockpit.service` and `sudo journalctl -u heishamon-cockpit.service -f`. For removal, run `sudo systemctl disable --now heishamon-cockpit.service`, remove `/etc/systemd/system/heishamon-cockpit.service` with sudo, then run `sudo systemctl daemon-reload`. Application files/data remain. See [service setup and diagnostics](SERVICE.md) for details and limitations.

## Update an existing installation

Run `sh update-linux.sh` inside the installed application directory.
For older installations follow [the migration steps](UPDATE.md).
Stop manual instances first. Updating a running service restarts it and reconnects to MQTT.

## Start and check

If service installation was selected, the application is already running. Use the service commands below instead of starting a second instance. Otherwise start it manually:

From the installation directory, run (use `~/heishamon-cockpit` if the installer selected the fallback):

```sh
cd "$HOME/.local/share/heishamon-cockpit"
./Cockpit.Web
```

If you selected another directory, use that directory instead. Starting without `Source=simulator` connects to the configured MQTT broker. Open `https://localhost:5080/` on the Linux computer, or `https://<linux-ip>:5080/` from another computer, using the port chosen during setup. On Linux, `hostname -I` shows the current IP addresses. Sign in as the new administrator. Check the displayed connection status and measurements, and review the topic base under Settings. Stop the application with `Ctrl+C`.

The installed application listens on all IPv4 interfaces and requires HTTPS and login. Your firewall must allow the chosen port for the clients you want to use. The certificate is self-signed; it contains the machine's IPv4 addresses at installation time. Verify its fingerprint through a trusted channel before trusting it on each client. A changed IP address or a certificate from an earlier installation may cause a name mismatch and requires a suitable replacement certificate.

To start without contacting the real broker, use `Source=simulator ./Cockpit.Web`. Simulated values are not measurements from the real installation.

A systemd service with automatic startup is optional (default no). Firewall rules, certificate trust and backup jobs are not configured. To restrict a future start to this machine, set `Access:ListenAddress` to `localhost` in the local configuration. Non-loopback access requires HTTPS and login. Before enabling any physical control, review [CONTROL-SETUP.md](CONTROL-SETUP.md) and [SUPPORTED-DEVICES.md](SUPPORTED-DEVICES.md), verify the actual device and firmware, and decide on each real-world test separately.
