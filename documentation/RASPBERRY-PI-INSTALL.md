# Raspberry Pi installation

This installer targets **64-bit Raspberry Pi OS on ARM64**. The 32-bit operating system is not supported. The tested hardware is a Raspberry Pi 5 with Debian 12 ARM64; Raspberry Pi OS specifically has not been independently verified.

## Method 1: Install the signed package

Use the account that will run Cockpit. On Debian or Ubuntu, install the
prerequisites, then download the launcher.

```sh
sudo apt-get install python3 openssh-client curl ca-certificates
curl --fail --location --proto '=https' --tlsv1.2 https://raw.githubusercontent.com/kretzp/heishamon-cockpit/master/installation/bootstrap-raspberry-pi.sh -o "$HOME/heishamon-bootstrap-raspberry-pi.sh"
# Review the script and verify the publisher key before running.
sh "$HOME/heishamon-bootstrap-raspberry-pi.sh"
```

The default destination is `$HOME/.local/share/heishamon-cockpit`. To choose another
new directory, append `"$HOME/.local/share/heishamon-cockpit"` with the desired path. An existing installation
is never overwritten. See [trust and offline installation](UPDATE.md).

## Method 2: Install from an existing checkout

Run `sh installation/install-raspberry-pi.sh` in the checkout to install the same stable package.
To compile the checkout instead, use `sh installation/install-source-raspberry-pi.sh`.
See [build prerequisites](INSTALLATION.md#developer-builds).

## Setup prompts

Yes/no questions accept `yes`/`y` and `no`/`n` regardless of case; Enter defaults to no. Invalid answers display a message and repeat the same question.

Enter a new administrator username and password of at least 12 characters. Enter the MQTT broker address, port (default `1883`), HeishaMon topic base (default `panasonic_heat_pump`), TLS choice (default `no`), and broker credentials if required. The topic base must not include `/main/`, `/extra/`, a trailing slash or wildcards. Passwords are entered without echo.

Choose the web interface port (default `5080`) and whether to allow heat-pump control (default `no`, read-only). Enabling control requires broker credentials and explicit confirmation of the device profile, installation and other controllers. Setup creates an empty SQLite account database and a self-signed HTTPS certificate. It starts the application and connects to the broker only if you choose service installation at the final prompt.

## Optional service installation

At the final automatic-service prompt, **Enter means no**. Choosing yes uses `sudo` to install **heishamon-cockpit.service**, enables it at boot and starts it immediately, opening the MQTT connection. A running systemd system manager is required. Run setup as the normal application user; the service keeps that user's UID/GID. For an existing service, choose Abort (`a/A`), Delete and reinstall (`d/D`), or Start (`s/S`); invalid input repeats the question. Enter defaults to Abort. Failure preserves the application for manual startup.

Use `systemctl status heishamon-cockpit.service`, `sudo systemctl start heishamon-cockpit.service`, `sudo systemctl stop heishamon-cockpit.service` and `sudo journalctl -u heishamon-cockpit.service -f`. For removal, run `sudo systemctl disable --now heishamon-cockpit.service`, remove `/etc/systemd/system/heishamon-cockpit.service` with sudo, then run `sudo systemctl daemon-reload`. Application files/data remain. See [service setup and diagnostics](SERVICE.md) for details and limitations, including home-directory availability at boot.

## Update an existing installation

Run `sh update-raspberry-pi.sh` inside the installed application directory.
For older installations follow [the migration steps](UPDATE.md).
Stop manual instances first. Updating a running service restarts it and reconnects to MQTT.

## Start and check

If service installation was selected, the application is already running. Use the service commands below instead of starting a second instance. Otherwise start it manually:

```sh
cd "$HOME/.local/share/heishamon-cockpit"
./Cockpit.Web
```

If you chose a different directory, or the installer selected `~/heishamon-cockpit`, use that directory instead. The application now connects to the configured broker. Open `https://<raspberry-pi-ip>:5080/` from a browser, substituting the Pi's address and the selected port. Use `hostname -I` on the Pi to find its current addresses. Sign in as the administrator and check the connection and readings. Stop the application with `Ctrl+C`.

The installed application listens on all IPv4 interfaces and requires HTTPS and login. Allow the port through the firewall for the clients you intend to use. The certificate is self-signed and contains the Pi's IPv4 addresses at installation time. Verify its fingerprint through a trusted channel before trusting it on a client. A later IP address change can require a suitable replacement certificate.

To check the application without contacting the configured broker, use `Source=simulator ./Cockpit.Web`. Simulator values are not measurements from the installation. Before enabling physical control, review [CONTROL-SETUP.md](CONTROL-SETUP.md) and [SUPPORTED-DEVICES.md](SUPPORTED-DEVICES.md), and verify the device, firmware and other controllers.

A systemd service with automatic startup is optional (default no). Firewall rules, certificate trust and backup jobs are not configured. To restrict future starts to the Pi itself, set `Access:ListenAddress` to `localhost` in the local configuration. Non-loopback access requires HTTPS and login.
