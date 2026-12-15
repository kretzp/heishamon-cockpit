# Release 1.4.0

## Before updating

Back up the installation and its data before starting. Keep the backup
together with the matching application version for recovery.

Use the familiar installation and update commands for signed releases.
The launcher verifies both signatures and stores the public signer beside the
installation. For the first update of an existing source installation, follow
[the migration instructions](UPDATE.md#first-update-from-a-source-installation).
The source build remains available through the `install-source-*` scripts.

Follow the [update instructions](UPDATE.md) for your platform. After restart,
check sign-in, the displayed version, the broker connection and recorded data.

## Changes for operators

Remembered sessions expire after seven days without an authenticated request
or 30 days in total. An open dashboard can send background requests. Existing
sessions initially use their issue time as the last activity time.

When changing MQTT brokers, explicitly choose how to handle the saved
credentials. The [installation guide](INSTALLATION.md) also explains optional
client certificates and how to export existing keys to a protected directory.
Keep the original keys until you have verified recovery.

To require a separate browser confirmation for MCP changes, follow the
[MCP guide](MCP.md). The option is off by default. Review the proposed
values before approving a shorter retention period.

Daily energy totals can be recalculated when late readings arrive. The
application preserves archived totals when raw readings expire. Charts load
on demand, so the first chart may take a moment to appear.

For container installations, check the volume permissions and resource limits
in the [container guide](CONTAINERS.md) before restarting.
