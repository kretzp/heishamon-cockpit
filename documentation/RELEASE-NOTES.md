# Release notes

## 1.4.0 — Updates, sessions and daily energy totals, 2026-12-15

- The familiar install and update scripts now download signed packages with the runtime included. The launcher stores the public key automatically. Developers can still build from source.
- Remembered sessions expire after seven days without an authenticated request or 30 days in total. You can now require browser approval for MCP changes.
- Daily totals account for late readings. Archived totals are preserved when old readings expire.
- Charts load on demand. If a chart fails to load, you can still navigate the dashboard.

## 1.3.0 — Diagnostics beta, temperature-standardized comparisons and security fixes, 2026-12-11

- Mark the optional Diagnostics navigation and page heading as beta (German: "Diagnose - beta"). Enable it under Settings > Diagnostics for the current browser. Recorded-data analysis is advisory, never an overall plant score or automatic heat-pump control.
- Add evidence-based system checks, compressor cycling and defrost analysis, and a hot-water charge diary. Show scoped verdicts, supporting durations, missing-data limitations and links to matching history. Credit the Wärmewacht project for the diagnostic inspiration.
- Calculate separate heating and hot-water performance factors from unrounded paired heat/electricity sums, with source attribution, auxiliary electricity, defrost and explicit standby accounting. Support periods up to 90 days with daily caches, progress and cancellation; missing readings remain excluded.
- Compare completed Berlin calendar periods by outdoor-temperature bins and add a symmetric temperature-standardized A/B heating comparison per proven common electricity source. Require two shared bins with seven heating days each and at least 80% of known classified heat and electricity on both sides. Reference electricity per 100 kWh heat is a comparison basis, not measured savings or certified seasonal efficiency.
- Preserve original samples while allowing explicitly operator-confirmed meter configurations to join acquisition sessions and verified legacy Shelly imports. Do not infer identity from local generation counters or similar readings. Existing installations remain separate until such dataset-specific evidence is recorded. Startup adds diagnostic cache and confirmation tables; older versions do not interpret this metadata. See the diagnostics and confirmed-meter guides for accounting boundaries and upgrade details.
- Fix cross-account login denial by limiting ordinary and remembered sessions per account with atomic capacity checks. Validate telemetry WebSocket and negotiation origins. Isolate CSV exports from the normal history reader pool and impose a 120-second download deadline with cancellation and snapshot cleanup. Update Microsoft.Bcl.Cryptography and bundled/container .NET runtimes to 10.0.16 for CVE-2026-128145.
- Refresh dependency and runtime lockfiles, third-party notices, translations and simulator regression coverage. Keep all previously supported releases in SECURITY.md and add 1.3.0. Production-data checks confirmed heating factors for 6 hours, 24 hours and 30 days under the shared verified meter configuration; these checks do not certify sensor accuracy. No paid AI scans are required for installation.

## 1.2.3 — Configurable CSV exports and historical sampling periods, 2026-12-05

- Before updating, stop Cockpit and create a database/installation backup, including SQLite WAL files, configuration, accounts, certificates and encryption keys. Version 1.2.3 applies a database migration automatically on startup. See the [backup commands for Docker, Windows, Linux and Raspberry Pi](https://github.com/kretzp/heishamon-cockpit/blob/1.2.3/documentation/HISTORY-SAMPLING.md#back-up-before-updating-to-123). Keep the backup for rollback; older versions cannot correctly interpret multiple sampling periods.
- Make the raw CSV row limit configurable under Settings > Plant & Data, directly before the daily completeness threshold. Keep 100,000 data rows as the default and allow 1,000–100,000,000; saved changes apply immediately without restarting Cockpit. The export period remains limited to 30 days, and the header does not count toward the limit. Addresses discussion #41.
- Stream CSV downloads from the server instead of building the entire response in memory. Check the actual row count before starting the response and export one consistent SQLite read snapshot while recording continues. Both history and individual measurement dialogs use the configured limit and the sampling periods in the selected range. Browsers still collect the download as a Blob before saving it.
- Allow changing the recording interval while keeping the same database and existing measurements. Administrators can select whole-second intervals from 5 to 300 that divide a day evenly, such as 30, 60, 120 or 300 seconds. Save and restart Cockpit to apply a new interval; existing installations keep their configured value unless an explicit interval is saved.
- Add an automatic SamplingPeriods database migration that initializes the original interval from existing metadata without rewriting samples. Record later intervals with their UTC start times. Changes begin on the next suitable grid boundary beyond the last stored interval and can leave a short transition gap; older data is not resampled.
- Evaluate historical completeness, paired temperatures, state durations, energy and COP using the intervals valid in each selected period. Weight numeric means by time, select a common aggregation grid for mixed periods, preserve missing observations and support historical REST/MCP query defaults and raw exports after interval changes. State tooltips identify the sampling intervals they span.
- Preserve source separation, single-writer protection, authentication and measurement freshness checks. Coarser recording loses short events; intervals above 120 seconds can reduce COP and alternative MQTT energy coverage. MCP CSV responses have a separate incremental limit of 131,072 UTF-16 characters, in addition to the existing 2 MiB response limit; use the browser download for larger exports.
- Document configuration, migration, export behavior and downgrade limitations in the history sampling guide and container instructions. Translate settings, export hints and release notes into all six UI languages, and add persistence, migration, streaming, boundary, concurrent-recording and desktop/mobile regression coverage. Keep the existing support policy and include 1.2.3 in SECURITY.md.

## 1.2.2 — Security hardening and history chart tooltips, 2026-12-03

- Separate OAuth consent display from consent submission so CSRF and account checks always run before authorization. Replace MQTT topic-prefix regex validation with bounded, linear ASCII segment validation.
- Keep certificate and hostname validation enabled in the HTTPS test, pass installer-test arguments without shell command strings, and use exact URL and chart-output assertions. Add OAuth and MQTT regression coverage for the CodeQL findings.
- Update vulnerable frontend dependencies: minimatch 11.0.10, glob 14.0.6, cross-spawn 7.1.2 and ws 7.5.14, with regenerated lockfiles.
- Keep history chart tooltips visible when inspecting measurements.

## 1.2.1 — Backup heater symbol in the system model, 2026-12-01

- Show the backup heater as an unlabelled heating-coil symbol above the indoor unit, or above the outdoor unit for models without an indoor unit. Keep it grey when off and orange with heat marks when on. Move the model heading clear of the symbol. Implements issue #40, proposed by sigma415.
- Use the existing live backup-heater status independently of compressor activity. Hide the symbol when the status is missing, invalid, stale, retained or disconnected. Include the current state in the diagram's accessible description and tooltip.
- Add status validation and rendering regression tests for all 96 catalogued model profiles. Preserve existing status panels and history charts; no new dependencies or database migration are required.

## 1.2.0 — Integrated MCP, chart customization and quiet mode priority, 2026-11-30

- Replace the Python stdio MCP bridge with Streamable HTTP in the C# backend. Existing clients must migrate to HTTP/OAuth; Python remains required by installation update tools, and the updater removes the obsolete installed bridge while preserving data and rollback backups.
- Add separate persistent admin switches for MCP activation and write access under Settings > MCP, both off by default and effective immediately. Display the write-risk and liability warning in all six UI languages.
- Authenticate MCP with existing Cockpit accounts and registered public OAuth clients using PKCE. Enforce current roles, account versions and scopes on every call; retain expiring owned drafts, explicit human confirmation and the existing device-control safety gates.
- Expose quiet mode priority and heating regulation through MCP with the same preparation, explicit confirmation and fresh readback safeguards. Verify Codex OAuth read access and one explicitly confirmed quiet-priority change locally; Claude and ChatGPT cloud-account connections remain unverified.
- Keep already-sent quiet-priority and heating-regulation commands pending when telemetry briefly ages past the freshness limit. Wait for fresh readback within the existing timeout, require fresh safety data before observing success and never automatically resend. Preserve all checks before sending and leave historical journal entries unchanged.
- Customize Overview and History charts with lines, bars or points, area fill, stepped lines, symbols, height, SVG/Canvas rendering and advanced JSON options. Save appearance per chart in the browser while preserving original measurements, quality gaps, tables and CSV exports.
- Add quiet mode priority throughout Control, Overview, the system model and state history, with Noise or Capacity labels and chart access. Read HeishaMon TOP141 Quiet_Mode_Priority and support confirmed SetQuietModePriority changes with current non-retained values and enabled control; this setting remains separate from the quiet-mode level.
- Add English server, Claude and ChatGPT setup guides covering local versus cloud access, static OAuth registration, scopes, backup, revocation and troubleshooting. Require English project documentation and provide a helper that regenerates lockfiles from actual publish graphs before checking all three supported runtimes.
- Update dependency lockfiles and license notices, and extend simulator, authentication, updater, language and desktop/mobile regression coverage. Correct the authentication-outage E2E selector to identify the session warning when an additional MCP warning is present.
- Pass all GitHub checks for application commit `05ad647`: 307 unit tests, 199 integration tests, desktop/mobile E2E, frontend checks, Docker simulator, Windows/Linux updater tests, locked solution restore and self-contained publishes for Windows x64, Linux x64 and Linux ARM64. Build and verify the ARM64 installation package with pinned tools; verify native ARM64 simulator startup on the Raspberry Pi. Test the journal correction with simulated telemetry without additional device commands.

## 1.1.0 — Heating regulation: comfort and efficiency, 2026-11-28

- Select Comfort or Efficiency under Control, next to Quiet mode. Changes use the existing explicit confirmation, command log and fresh readback; selecting a value alone sends no command.
- Show the current heating regulation in Overview and display both heating regulation and quiet mode above Hydraulics & energy flow in the system model, with buttons to open their charts. Preserve saved layouts and place the new control beside quiet mode.
- Record heating regulation as its own operating-state history chart with translated labels, exact intervals in the measurement dialog and gaps for missing or stale data. Existing history is preserved without backfilling older readings.
- Read HeishaMon TOP139 Heating_Control and send SetHeatingControl with 0 for Comfort or 1 for Efficiency, without retained commands. Keep this separate from TOP76 Heating_Mode, which selects the heating curve or a direct target.
- Explain the requirement to publish the HeishaMon installer topic group. Commands remain unavailable without fresh, non-retained values and enabled operator control; no automatic switching or configuration changes are introduced.
- Translate the new controls, statuses and explanations into all six supported languages. Add simulator, MQTT transport, history, confirmation and desktop/mobile regression coverage. No database schema migration is required; real-device write acceptance remains unverified.

## 1.0.7 — Daily consumption and outdoor temperature, 2026-11-27

- Store completed days in the history database on first access. Recalculate the current day and average valid outdoor temperature readings.
- View daily consumption in a separate calendar. Colour tiles by consumption, by temperature from −15 to +30 °C, or split each tile with consumption above and temperature below.
- Include average outdoor temperature in the daily CSV and export the COP history and heating curve as CSV.

## 1.0.6 — Saved chart colours and trend preferences, 2026-11-26

- Use red for flow temperature, blue for return temperature and orange for hot water
  temperature by default. Preserve previously saved custom colours.
- Add a Colours section above each numeric history chart to choose colours per
  measurement. Save choices in the current browser and share them with the
  corresponding single-measurement chart, including legends and trend lines.
- Remember the Smoothed trend curve (fit) selection separately for temperature,
  technical values, water pressure, power and COP history after navigation or reload.
- Synchronize saved colour changes between open views and browser tabs. Resetting
  a measurement chart restores its own default colour. Report unavailable browser
  storage without interrupting chart rendering.
- Add colour and preference regression tests and translated controls. No database
  migration is required; measurements, recording and CSV values remain unchanged.

## 1.0.5 — Optional overview temperatures and chart compatibility, 2026-11-24

- Show flow actual/target (TOP7) together as Flow / Target and hot water actual/target
  as Hot water / Target. Clicking either card opens both labelled curves, with
  both measurements in CSV and the value table. Remove the separate flow-target card.
- Add optional outdoor unit pipe (TOP21), evaporator outlet (TOP53) and compressor
  discharge (TOP50) temperature cards, hidden by default, with matching duotone symbols.
- Add Spread / Target with the existing TOP23 heating delta in kelvin; clicking
  opens both actual and target curves, table and CSV. Rename the indoor card
  Indoor / Target while preserving its configured MQTT sources and quality handling.
- Format all three new temperature readings with two decimal places in cards,
  chart tooltips and axes. Allow the German evaporator-outlet and compressor-discharge
  labels to wrap at the added hyphen before temperatur.
- Under Arrange tiles, choose visible cards separately for the upper readings,
  system measurements and the five lower operating-state cards (heat pump, heater,
  heating control, quiet mode and error status). Save visibility and order in the current browser while
  preserving existing order preferences. Hiding cards does not stop recording.
- Read the three additional temperatures from MQTT and include them in stored
  history, measurement charts and CSV export. Add simulator readings and labels
  in all six supported languages.
- Update echarts-for-react to 3.1.0, tailwind-merge to 3.7.1 and Playwright to
  1.65.1. Use the exported chart-core import to restore frontend, Docker and E2E builds.
- Extend MQTT subscription, history and desktop/mobile regression coverage for
  the optional temperatures and saved card visibility. No database migration is required.

## 1.0.4 — MQTT temperature sources and remembered sign-in, 2026-11-23

- Move the MQTT house-temperature configuration from Configure model to the new
  Settings → Temperature data tab, preserving existing topics and payload paths.
- When enabled, use the MQTT reading as Indoor in temperature history, its CSV
  export, the overview tile and the tile's measurement chart, as well as the house drawing.
  Disabling restores the indoor-unit source. Saved changes apply without a restart.
- Preserve stale and retained readings in live displays. Missing or invalid MQTT
  readings remain unavailable without falling back to the indoor unit; historical
  charts retain their existing quality gaps. Original indoor telemetry remains available.
- Add an independent MQTT house target-temperature source with its own checkbox,
  exact topic and payload path. Use it as Indoor target on the overview tile when
  enabled; otherwise retain the heat pump's target. Show an available MQTT target
  in smaller text below the house temperature, with both labels raised above the
  floor-heating drawing. Missing or invalid targets are hidden in the diagram.
  Both sources can share a topic with separate payload paths; neither sends setpoints.
- Add an unchecked Stay signed in on this device for 30 days checkbox. Opting in
  creates a persistent protected cookie with a fixed 30-day expiry; ordinary
  sign-ins keep their 30-minute lifetime. Remembered sign-ins survive browser,
  application and Docker restarts without saving passwords in the browser.
- Store only hashes of random remembered-session tokens in the account database.
  Signing out revokes the session immediately, including cookie replay. Password,
  role and account-status changes invalidate existing sessions. Preserve HTTP-only,
  HTTPS Secure and SameSite=Strict protections and existing control safeguards.
- Add the RememberedSessions table automatically to the account database and keep
  authentication protection keys in its sibling auth-keys directory. Preserve both
  in backups and updates; Docker keeps them on the existing /data volume. No telemetry
  database migration is needed. Existing users may need to sign in once after updating.
- Extend desktop, mobile, language and backend regression coverage for independent
  temperature sources, missing and stale values, settings persistence, remembered
  sessions, exact expiry, account changes, restart recovery and logout revocation.

## 1.0.3 — System model, MQTT room temperature and daily history, 2026-11-22

- Open measurement charts directly from the System model power overview,
  component status and measurement explorer, with the existing time ranges,
  chart settings and CSV export. Power charts follow heating, hot-water and
  cooling operation.
- Preserve measurement aliases and show the System model context in chart
  details. Explain that model identifiers have no measurement history.
- Simplify the chart header by removing the duplicate language selector.
- Align date fields and range actions in measurement charts and history.
- Refine the hydraulic diagram with straight supply and return connections,
  aligned home and heating circuits, and clearer pipe and label placement.
- Animate flow through floor heating and radiators in both heating circuits,
  through the hot-water tank coil and through the buffer. Route the hot-water
  supply into the lower-left tank connection and the return out of the upper-right
  connection. Move the buffer into the shared return immediately after the house,
  keeping the second heating-circuit supply clear of it.
- Show the reported flow target temperature (HeishaMon TOP7) above the supply
  pipe alongside the actual temperature. Display missing or invalid temperatures
  as `-`, while keeping stale and retained temperatures visible, including the
  last MQTT room temperature after a disconnect. Animation still requires fresh data.
- Add an optional MQTT room-temperature source under Configure model, with an
  exact topic and payload path using the configured broker. When enabled, it
  replaces the room temperature in the house drawing. Saving applies without
  restarting; disabling restores the indoor-unit reading. Existing installations
  default to disabled, and the original indoor telemetry remains unchanged.
- Add a daily-history completeness threshold under Installation & data storage,
  defaulting to 20 h and configurable from 1 to 24 h. Apply it immediately to past
  calendar days, status labels and CSV exports without changing recorded data or
  calculated energy. Preserve current/future/missing days and handle daylight-saving
  day lengths correctly.
- Show an active Sterilisation mode from fresh TOP69 status, including electric
  heating with the compressor stopped, and append the TOP70 sterilisation target
  after the normal hot-water target in the diagram and overview. Defrost and Off
  retain priority; stale status never announces an active cycle.
- Add an About page between Settings and Logout with direct repository,
  Discussions and Issues links, installed version and release notes in all six
  supported languages. Bundle the version-matched notes during the build and
  reject missing or outdated translations instead of showing stale release text.
- Extend desktop, mobile and language regression coverage for chart access,
  operating modes, diagram geometry, range-control alignment, MQTT temperature
  quality, retrospective daily completeness and localized About content.
- No database migration is required.

## 1.0.2 — Additional heat pump models, 2026-11-18

- Add model IDs 91–95, including the revised 5 kW L-series split,
  16 kW M-series T-CAP monoblock, 12 kW K-series T-CAP split,
  revised 9 kW L-series All-in-One and 7 kW K-series split.
- Assign ID 91 to the previously recognized local L-series signature while
  preserving existing model IDs and hexadecimal identification.
- Add matching housing profiles to the system model and hydraulic prototype and document
  the indoor/outdoor units, kit names, power ratings and phases.
- Extend regression coverage for numeric IDs, exact signatures and formatting
  variations. Unknown model revisions continue to display their raw identifiers.
- No database migration is required.

## 1.0.1 — Pump-speed circulation and mobile system model, 2026-11-17

- Determine circulation from valid, current pump speed instead of water flow.
  With the compressor stopped, positive rpm indicates Circulation and zero rpm
  indicates Standby. Unavailable or invalid pump speed leaves the activity Unknown;
  water flow is never used as a fallback.
- Drive pump rotation and water-flow animation tempo from pump speed. Keep water
  flow visible as a measurement, including when it disagrees with pump speed.
- Add an Off activity for a heat pump reporting `heatpumpState = 0`. Defrosting
  retains priority, and valid pump run-on remains animated while the unit is Off.
- Fit the complete system diagram to mobile and tablet widths without horizontal
  scrolling. Preserve the existing desktop diagram layout and sizing.
- Extend regression coverage for pump-speed quality, conflicting flow readings,
  Off activity, animation timing and complete mobile diagram visibility.
- Update the English System model guide. No database migration is required.
- Fix a timing race in the stale-session E2E regression: finish startup session
  reads before delaying access checks, so cancelled component requests cannot
  cause a timeout. Preserve the check that an older successful session response
  cannot restore access after a newer unauthorized response. This changes tests
  only; installed applications do not require another update.

## 1.0.0 — Animated Aquarea system model, 2026-11-15

- The animated system model was inspired by
  [heatpump-hydraulic-card](https://github.com/Sturmi77/heatpump-hydraulic-card)
  by [Sturmi77](https://github.com/Sturmi77).
- Make Anlagenmodell the initial view, ahead of Overview. Select proportionate
  outdoor and indoor housings automatically from all 91 legacy model IDs and
  the confirmed local L-series signature. Unknown models use a neutral drawing.
- Animate pumps, fans and pipe flow from valid live measurements, with distinct
  heating, cooling, hot-water, defrost, circulation and idle states. Keep rotor
  axes fixed during animation and telemetry updates.
- Save one or two heating circuits, floor heating/radiators, storage and display
  options per installation. Only administrators can edit them; saves require
  CSRF protection and a matching settings revision.
- Place component selectors beneath the animated desktop diagram and show
  their measurements in the wider status panel to its right. Increase the
  diagram size, labels and measurement text for better readability while
  preserving device proportions. Add a searchable measurement explorer and
  translations for all supported languages.
- Exclude local runtime data from published applications so development and
  preview JSON files cannot enter installation packages.
- Show flow temperature, return temperature, temperature difference and water
  pressure with exactly two decimal places throughout the System model view.

- Recognize the operator-confirmed signature `E2 D5 0B 34 99 83 92 0D 27 98`
  as **Panasonic WH-SDC0509L3E5 / WH-WDG05LE5**. Match this exact signature
  without assigning an unofficial numeric model ID or matching other unknown
  revisions. Existing model IDs, control permissions and history remain unchanged.

## 0.9.6 — Reliable setup and automatic model identification, 2026-11-15

- Fix [#10](https://github.com/kretzp/heishamon-cockpit/issues/10): initial
  installation with anonymous MQTT no longer aborts at control authorization.
  A separate question explains anonymous-access security risks and asks the
  operator to accept them and enable control at their own risk. `yes`/`y`
  permits control only after the device and conflicting-controller confirmations;
  `no`/`n` or Enter completes installation read-only. Declining a later control
  confirmation also continues read-only.
- Save anonymous-control consent explicitly and honor it in runtime control
  authorization. Existing configurations default this consent to false;
  anonymous broker access alone does not authorize control. Credentialed
  authorization and the credential requirements of bounded live tests remain
  in place.
- Validate the initial administrator password immediately. A password outside
  the 12–128-character range or a mismatched repeat triggers another prompt
  before continuing to MQTT configuration. End-of-input cancels setup.
- Document configuration-only retries with `./Cockpit.Web --setup-installation`
  on Linux/Pi or `.\Cockpit.Web.exe --setup-installation` on Windows. Unfinished
  initial setup can be repeated using the existing binary without rebuilding
  or opening an MQTT connection. Existing accounts and configuration are not
  overwritten; successful installations use the web Settings for changes.
- Fix [#12](https://github.com/kretzp/heishamon-cockpit/issues/12): identify the
  heat-pump model from HeishaMon TOP92 (`main/Heat_Pump_Model`) instead of
  displaying a fixed L-series model. Settings and the application header show
  the detected indoor/outdoor models. Unknown identifiers remain visible as
  raw values; missing or invalid identifiers do not fall back to an L-series
  model. Support hexadecimal identifiers and legacy numeric model IDs.
- Treat model identification as optional metadata. Missing TOP92 does not
  degrade measurement freshness or block other telemetry. Retained identifiers
  can identify a model but do not establish fresh measurements for commands;
  model identifiers are excluded from numeric history queries.
- Replace the manual L-series profile dropdown with the detected model and
  retain explicit control confirmations for HeishaMon-connected Aquarea models.
  Existing saved L-series control profiles remain compatible. Detection itself
  does not enable control, change command ranges, or verify firmware and
  individual command compatibility.
- Fix a race in the isolated MQTT heating-curve integration test. Wait for new
  receipts of unchanged fields as well as matching values before acknowledging
  each readback. Add a partial-readback regression and a per-step assertion;
  production control behavior and timeout limits are unchanged.
- Update release version metadata and regenerate the affected dependency
  lockfiles for Windows x64, Linux x64 and Linux ARM64. No database schema
  migration is required; existing history, accounts and broker settings remain
  compatible.

See [configuration retries](LINUX-INSTALL.md#repeat-configuration-without-rebuilding),
[control setup](CONTROL-SETUP.md) and [model identification and limits](SUPPORTED-DEVICES.md).

## 0.9.5 — Settings layout and usability, 2026-11-12

- Organize settings into five sections: system and data, MQTT connection,
  control and relays, power measurements, and users and access.
- Add consistent field labels, helper text, toggle switches, expandable account
  editors and save/discard actions for each section. Align broker host and port
  inputs even when only one field has helper text.
- Save each section independently while preserving unsaved drafts elsewhere.
  Detect conflicting remote changes when refreshing another section, retaining
  the existing server-side revision checks.
- Preserve role restrictions, MQTT editing locks and explicit control
  confirmations. Show the required retention-reduction confirmation in relay
  and power settings while a saved reduction is awaiting restart.
- Support desktop and mobile layouts, keyboard navigation, all three themes
  and all six interface languages. Update the feature guides for the new
  navigation and save actions.
- No database schema migration is required. Existing data, settings and control
  permissions are preserved.

## 0.9.4 — Relay switching and status history, 2026-11-12

- Add two optional relay cards to **Overview → Anlagenstatus**, using the large
  metric-card layout with relay icons, receipt time, message age, quality and
  retained-state metadata.
- Enable the cards through **Settings → Enable Relay Switching**. The setting is
  disabled by default and takes effect without restarting. Switching additionally
  requires a writer/admin account and enabled device control.
- Provide accessible toggle switches with a clear on/off position, theme-aware
  color, keyboard focus and a larger touch target. Toggle clicks send directly,
  without an additional confirmation dialog; clicking elsewhere opens history.
- Publish nonretained `0`/`1` commands to the HeishaMon relay topics. Wait for
  matching feedback, show pending and unconfirmed states, avoid unchanged-value
  commands, and never retry automatically. Reconnection and permission changes
  are checked before sending.
- Add Heizstab-style on/off history diagrams and state labels for both relays.
  Preserve gaps and reject mixed-state averages. History follows the configured
  sampling interval; retained-only readings do not establish valid history.
- Document relay setup, permissions, MQTT topics and troubleshooting, plus Docker
  update, full-data backup and rollback procedures. Refresh the README image.
- Relay topic behavior was tested with **HeishaMon v4.3.1 on the ESP32 large
  board**. Hardware/firmware support is not detected automatically. No history
  database schema migration is required; existing settings default relay
  switching to off.
- See [relay usage](RELAYS.md) and [container updates](CONTAINERS.md).

## 0.9.3 — Container deployment, 2026-11-12

- Add a Dockerfile and Compose configuration for Docker and Podman, with an
  unprivileged runtime user and persistent installation data.
- Keep image builds non-interactive. Configure accounts, HTTPS certificates and
  MQTT settings afterwards through the existing interactive installation setup;
  credentials are stored in the data volume rather than the image.
- Update the pinned .NET SDK and installer build tooling to 10.0.404.
- Add a Linux x64 Docker CI job for relevant pull requests and pushes to `master`.
  Its isolated, read-only simulator checks frontend assets, health endpoints,
  the unprivileged user and recorded history across container recreation.
  The initial GitHub Actions run passed; Podman execution remains unverified.
- See [container installation and operation](CONTAINERS.md) for setup, storage
  and network access instructions.

## 0.9.2 — COP mode separation, 2026-11-11

- Preserve separate heating and hot-water COP measurements in partially covered buckets.
- Show partial measurements as isolated points with coverage; keep missing intervals
  visible in the value table and avoid connecting gaps or mixing operating modes.
- Update version metadata and all affected package lockfiles for supported installers.
- Keep installation-specific migration tooling and records in the separate legacy
  Wärmepumpe repository rather than distributing them with the application.

## 0.9.1 — Alternative power measurements, 2026-11-11

- Configure two external MQTT electrical power channels for heat pump and heater.
- Apply source changes without an application restart and preserve configuration
  while the feature is disabled.
- Record source selection and configuration generations for historical COP and energy.
- Use original imported Shelly samples for daily energy without double-counting
  converted samples; preserve measured zero, missing intervals and per-channel coverage.
- Add dashboard tiles, source labels, CSV fields and translated settings.
- See [alternative power measurements](alternative-power.md) for configuration and limits.

## Initial version

- HeishaMon MQTT monitoring, SQLite history, charts and CSV export.
- COP overview and history using HeishaMon Extra power readings. Individual valid history points remain visible across gaps.
- Administrator, reader and reader/writer accounts.
- Administrator configuration of users, broker connection and topic base.
- Explicitly confirmed heat-pump commands and control-mode switching without restarting the application.
- Authenticated MCP stdio bridge.
- Windows x64, Linux x64 and Raspberry Pi ARM64 source installers.
- English, German, French, Spanish, Italian and Portuguese interface languages.

Known platform and device limits are documented in [compatibility](COMPATIBILITY.md) and [supported devices](SUPPORTED-DEVICES.md). Services, automatic startup, firewall rules, certificate trust and backup jobs are not installed automatically. Existing installations are not upgraded by the fresh-install scripts.
