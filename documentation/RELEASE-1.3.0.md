# Release 1.3.0

Released on 11 December 2026. Diagnostics remains an optional beta feature.
Enable it in Settings > Diagnostics for each browser; the main navigation and
page heading display **Diagnose - beta** in German. Existing visibility and
navigation preferences are preserved.

## Features and interpretation

The [diagnostics guide](DIAGNOSTICS.md) describes the system check, compressor
cycles, defrost, hot-water diary and energy balances. Results apply only to
their stated observations and coverage. They do not operate the heat pump or
replace a professional assessment.

The [temperature-standardization design](WEATHER-NORMALIZED-COMPARISON.md)
defines the A/B reference calculation, eligibility thresholds, energy exclusions
and interpretation limits. It uses completed Berlin calendar days and keeps
unproven electricity configurations separate. Reference values are neither
measured savings nor a certified seasonal performance factor.

The [confirmed meter guide](POWER-MEASUREMENT-PROFILES.md) explains explicit
dataset-specific identity evidence for acquisition generations and verified
historical Shelly profiles. A fresh installation does not assume that two
sources are equivalent. Raw samples and original session identifiers remain
unchanged.

## Security corrections

- Ordinary and remembered login sessions have independent per-account limits.
  Atomic checks prevent concurrent requests from exceeding the limit. A reader
  cannot consume another account's capacity.
- Telemetry hub middleware rejects supplied origins that do not match the
  effective scheme, host and port. It covers WebSockets and negotiation, after
  trusted forwarding. Authentication remains required where configured.
- CSV downloads use one dedicated, nonqueued export slot rather than the
  normal history reader pool. A 120-second deadline covers the download;
  cancellation releases SQLite snapshots even when output stalls.
- Microsoft.Bcl.Cryptography and bundled/container .NET runtimes use 10.0.16
  for CVE-2026-128145. Updating only a host SDK does not patch existing
  self-contained installations: install rebuilt application packages.

The corresponding fixes in commit `9cb84a5` passed GitHub CI with 514 unit and
367 integration tests. Four AI-scan alerts were manually reviewed and closed
as **Mitigated**, with commit and regression evidence recorded on each alert.
The dependency alert was automatically marked **Fixed**. The subsequent full
AI scan could not finish because its monthly Copilot quota was exhausted;
manual closure does not claim a successful full AI rescan. No paid quota was
enabled.

## Upgrade and data compatibility

Startup automatically adds the diagnostic daily-cache and confirmed-meter
metadata tables. Keep the existing SQLite database, configuration, accounts,
certificates and encryption keys together. Diagnostic cache entries can be
rebuilt; missing raw energy or weather measurements cannot be reconstructed.
Older application versions do not interpret the new diagnostic metadata.
Follow the existing installation's update procedure and its rollback policy.
This release task does not change any running installation or create a backup.

On 11 December, the already deployed security-fix Docker image showed heating
AZ values of 5.07 (6 hours), 5.18 (24 hours) and 4.44 (30 days). All three used
one confirmed meter configuration, and the UI correctly retained its partial
balance warnings for measurement gaps. These moving-window observations are
deployment evidence, not fixed expected values or sensor calibration.

The [release notes](RELEASE-NOTES.md) and in-app release notes describe the
changes in all six UI languages. [SECURITY.md](../SECURITY.md) adds 1.3.0 while
preserving support for all previously listed releases.
