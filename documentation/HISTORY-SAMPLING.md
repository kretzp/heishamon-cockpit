# History sampling intervals

Available from **1.2.3**. These settings are under **Settings > Plant & Data**.

## Back up before updating to 1.2.3

**Stop Cockpit and create a verified backup before installing 1.2.3.** Startup
automatically migrates the history database. Back up the entire installation's
data, not only the main `.db` file: include any SQLite `-wal`/`-shm` sidecars,
accounts, OAuth storage, settings, certificates, MQTT credentials and encryption
keys. A copy of a running SQLite database's main file alone is not a reliable
backup. Keep the backup private and outside the installation directory.

The examples below create backups only. Replace paths and service names with
those of your existing installation, and retain your existing Compose project
name and override files. If backup creation or verification fails, do not update.
For a manually started installation, close Cockpit normally before copying it.

### Docker Desktop / Docker Compose (PowerShell)

Run from the existing repository. Add the same `-p` and `-f` options originally
used for the installation to `$composeArgs`; changing them can select a different
container or volume. Build the new image before stopping the old service.

```powershell
$ErrorActionPreference = 'Stop'
$composeArgs = @('compose') # Include your existing -p / -f options here.
$backup = Join-Path $env:USERPROFILE ('CockpitBackups/before-1.2.3-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
docker @composeArgs build cockpit
if ($LASTEXITCODE -ne 0) { throw 'Build failed; the existing container remains in use.' }
docker @composeArgs stop cockpit
if ($LASTEXITCODE -ne 0) { throw 'Stop failed; do not copy a running database.' }
New-Item -ItemType Directory -Path $backup -ErrorAction Stop | Out-Null
docker @composeArgs cp 'cockpit:/data/.' $backup
if ($LASTEXITCODE -ne 0) { throw 'Backup failed; do not recreate the container.' }
Get-ChildItem -LiteralPath $backup -Recurse -File
```

Check that the backup contains the expected databases, installation settings,
certificate and key directories. Then update only the application, preserving
its existing volume:

```powershell
docker @composeArgs up -d --no-build --no-deps cockpit
if ($LASTEXITCODE -ne 0) { throw 'Update failed; retain the backup and existing volume.' }
docker @composeArgs ps
```

See [container updates and rollback](CONTAINERS.md#updating-an-existing-installation-without-losing-data)
for restoring into a separate volume with the correct application ownership.
Never remove the data volume or use `docker compose down -v` to update.

### Windows service (elevated PowerShell)

Use the actual installation directory, not the source checkout. The default
installer service is `HeishaMonCockpit`; use its actual name if customized.

```powershell
$ErrorActionPreference = 'Stop'
$installation = 'C:\path\to\HeishaMonCockpit'
$backup = Join-Path $env:USERPROFILE ('CockpitBackups/before-1.2.3-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
Stop-Service -Name HeishaMonCockpit -ErrorAction Stop
(Get-Service -Name HeishaMonCockpit).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
New-Item -ItemType Directory -Path $backup -ErrorAction Stop | Out-Null
Copy-Item -LiteralPath $installation -Destination $backup -Recurse -ErrorAction Stop
Get-ChildItem -LiteralPath $backup -Recurse -File
```

Verify the copied installation, particularly `data`, local settings, accounts,
certificates and keys. Continue with the [Windows updater](UPDATE.md), supplying
the same installation directory. Since you stopped the service yourself, start
it after the successful update with `Start-Service HeishaMonCockpit`.

### Linux and Raspberry Pi (systemd)

The same steps apply to **Linux x64 and Raspberry Pi ARM64**. Use the actual
installation directory and registered unit name. The standard installer uses
`heishamon-cockpit.service`; a customized Raspberry Pi installation might use a
different name. If the installation path is a release symlink, resolve it with
`readlink -f` first. The backup directory must be outside that resolved path.

```sh
set -eu
installation=$(readlink -f /absolute/path/to/HeishaMonCockpit)
service=heishamon-cockpit.service # Replace with the registered unit if different.
backup="$HOME/cockpit-backups/before-1.2.3-$(date +%Y%m%d-%H%M%S)"
test -d "$installation/data"
sudo systemctl stop "$service"
if sudo systemctl is-active --quiet "$service"; then
  echo 'Service is still running; do not copy the databases.' >&2
  exit 1
fi
umask 077
mkdir -p "$(dirname "$backup")"
mkdir "$backup"
sudo tar --dereference --acls --xattrs -C "$installation" -czf "$backup/installation.tar.gz" .
sudo chmod 600 "$backup/installation.tar.gz"
sudo tar -tzf "$backup/installation.tar.gz" > /dev/null
sudo sha256sum "$backup/installation.tar.gz"
```

Inspect the archive's file list with `sudo tar -tzf "$backup/installation.tar.gz"`
and verify that it includes the expected databases and private configuration.
The `--dereference` option includes the contents of linked directories, including
a shared `data` directory outside the release folder. Inspect those links before
running the command and ensure that the backup destination is not reachable
through one of them. Configuration or databases configured at external paths
without an installation symlink need an additional backup of those locations.
This is especially relevant to Raspberry Pi installations with release folders
and a shared data directory. Retain the original directory layout for restore.

Use the [Linux/Raspberry Pi updater](UPDATE.md) with the same installation
directory. After a successful update, run `sudo systemctl start "$service"`,
check `sudo systemctl status "$service" --no-pager`, and verify `/health/ready`
at your existing HTTPS address. Starting Cockpit reconnects to its configured
MQTT broker; these backup commands do not change heat-pump settings.

Restore only while Cockpit is stopped. Preserve the pre-update archive and the
failed installation for diagnosis; do not overwrite the only copy of either.
Restoring an older executable alone does not undo the database migration.

## Change the recording interval

Administrators can change **Settings > Plant & data > Recording interval in
seconds**. The allowed whole-second values are 5–300 and must divide 86,400
without a remainder (for example 30, 60, 120 or 300). Save and restart Cockpit
using the installation's usual service controls. The saved setting takes
precedence over `History:SampleSeconds`; installations without a saved value
continue to use that configuration value, defaulting to 30 seconds.

The history database stays at the same path. An automatic EF migration adds
`SamplingPeriods`, initially populated from the existing database metadata.
Existing samples and events are preserved. Each change records the new interval
and its UTC start time when recording resumes. The start is rounded forward to
the new grid, beyond the last stored sample's interval. No samples are backdated
or rewritten; a transition can therefore leave a short gap.

The legacy metadata continues to describe the original interval. Later periods
are stored separately in `SamplingPeriods`; the active recorder interval is
reported by `/api/v1/storage`, together with the recorded periods and current
`csvMaxRows`. Historical REST and MCP requests without an explicit aggregation
bucket use a grid compatible with the selected periods. Explicit buckets must
be multiples of every sampling interval present in the selected range.

Selecting a historical range uses the sampling intervals valid in that range.
Completeness and paired temperatures count expected slots per period. States
use their historical durations; energy and COP require consecutive observations
according to the historical interval. Numeric means are weighted by the recorded
time span, so periods with finer sampling do not dominate mixed-period averages.
CSV remains a raw export with a 30-day limit. Its row limit defaults to 100,000
and can be changed immediately by an administrator under **Plant & data >
Maximum CSV rows**, directly before the daily completeness threshold. Allowed
values are 1,000–100,000,000 data rows; the header does not count. The setting is
saved with the installation settings and applies without a restart. Availability
counts the slots of all selected periods. The backend checks the limit against
one database read snapshot before streaming the download; it does not load all
rows into memory. Concurrent recording cannot change that export's row set.
MCP's `export_csv` returns JSON rather than a download and separately limits CSV
text to 131,072 UTF-16 characters before buffering, in addition to the MCP host's
2 MiB response limit. Use the browser download for larger exports. The browser
currently collects the response as a Blob before saving it; server-side streaming
does not remove client-side storage requirements.

Coarser recording loses short events. Freshness limits still apply independently
of sampling: COP and alternative MQTT power use a 120-second maximum age, so
intervals above that can leave efficiency and energy coverage incomplete. They
are not treated as continuous measurements merely because a coarser grid was
selected. Raw legacy Shelly energy archives keep their separate timing rules.

Do not run two instances against one database or mix simulator and real MQTT
sources. Retain the normal pre-update backup: older versions cannot correctly
interpret a database containing multiple sampling periods. Downgrading the
schema or editing the legacy metadata is not a conversion to a single interval.
