# Cockpit 2.0 — Heat pump diagnostics inspired by Wärmewacht

Status: Implemented diagnostic slice with a separate future product proposal.
Baseline: Cockpit 1.2.3. Upstream reference:
[Wärmewacht v0.23.3](https://github.com/waermewacht/integration/releases/tag/v0.23.3)
at commit `8f8b38b58ed1c275b9f01aac61f1be0d6cd35b8c`.

## Implemented scope (2026-12-09)

The development build now provides **Anlagencheck**, **Takte & Abtauung**, **Effizienzanalyse**
and **Warmwasser-Ladetagebuch**. The authoritative description of their current behavior,
quality labels, thresholds and accounting boundary is
[Diagnostics](DIAGNOSTICS.md). Cycling method `compressor-short-runs` version `4`
and energy method `waermewacht-energy-v4` use recorded valid, non-retained data.
They do not reapply the instantaneous-COP age, skew or minimum-power filters.

Implemented: real and defrost-related starts, cooling, completed-run statistics,
short/critical assessment with defrost-start exclusion, shared short-section mode
inference, long-outage runtime exclusion, measured/derived/excluded durations,
separate heating/DHW and combined performance factors, source provenance,
hh:mm:ss durations, mobile runtime layout, and HeishaMon/Wärmewacht credits.
The read-only endpoints retain the existing authentication and history error
handling. No measurement schema, device settings or control permissions change.

The single-period outdoor profile is implemented under Effizienzanalyse:
completed Berlin days, fixed 2 °C daily-mean classes, original power pairs,
complete class energy, unclassified/known incomplete energy, separate sources,
visible coverage, sparse-day hints, chart and daily drilldowns. AZ uses energy
sums, without standby; no global cross-source ratio or fault verdict is added.
The two-period comparison includes recorded flow actual/target context and
explicit comparability limits. The period balance accepts up to 90 days plus
one DST hour; outdoor profiles and each A/B side accept up to 90 completed
Berlin calendar days. These calculations share a 120-second budget per request,
including reader-slot waiting and both A/B profiles. A revision-aware diagnostic
day cache, live progress and request cancellation are implemented. The cache
may persist disposable states; original measurements remain unchanged.

Deutsch: Zeitraumbilanz, Temperaturprofil und A/B-Vergleich unterstützen bis
zu 90 Tage mit einem Berechnungsbudget von 120 Sekunden je Anfrage.
Die UTC-Zeitraumbilanz erlaubt zusätzlich eine Stunde für die Zeitumstellung.
Fortschritt, Abbruch, getrennte Messkonfigurationen und der Diagnose-Tagescache
sind umgesetzt. Die Jahresauswertung bis 366 Tage ist bewusst auf 2027 verschoben.

The following sections retain the broader product proposal and future release
acceptance plan. Weather-normalized comparisons and release/package
qualification are not completed by this slice.
No version bump or public release is implied by this consolidation.

The initial Anlagencheck combines existing cycling evidence, operating-data and
energy completeness, and separately observed heater-signal activity. It adds no
generic low-AZ fault threshold or blanket system score. Heater meter energy and
reported on-time are separate; an external baseline does not prove heater use.
Two additional heater checks now assess mild-weather heating and qualified
normal DHW charges, with the pinned upstream thresholds and explicit Cockpit
meter/signal, weather-duration and cohort qualifications. See Diagnostics for
the independent seven-calendar-day and 30-day windows, exclusions and ratios.

## Product decision

The implemented DHW diary (method `dhw-charges-v1`) reuses normalized historical
mode and power observations, keeps defrost in the originating charge, shows
partial/uncertain bounds, source provenance and measured heater energy, and uses
the observed sterilization signal rather than a temperature-only assumption.
Its 0.2-kWh display minimum does not turn low-energy complete observations into
data gaps. UI details are limited to 100 while aggregates cover all charges.

Give operators a place to answer three questions: What changed? What evidence
supports it? What should I inspect next? The Cockpit already shows measurements,
COP and energy history. The new module turns that history into explainable
findings without replacing those views or writing to the heat pump.

Recommend 2.0 as a product milestone. Keep existing API, settings, dashboard and
installation compatibility. If public versioning follows strict SemVer and
there is no breaking change, release the same scope as 1.3.0 instead. Do not
introduce breaking changes to justify a number.

### Integration options

| Option | Value | Trade-off | Decision |
| --- | --- | --- | --- |
| Native Cockpit analytics using selected Wärmewacht methods | Works with existing HeishaMon/MQTT and local history, without Home Assistant | Requires a narrow C# port or adaptation, comparison fixtures and ownership of the supported subset | Recommended |
| Optional Home Assistant adapter reading existing Wärmewacht results | Useful to installations already running Wärmewacht and its recorder | Extra service, configuration, credentials and entity mapping | Later, only if demanded |
| Bundle the whole Python integration or embed its dashboard | Potentially faster visual prototype | Upstream runtime uses Home Assistant state events, recorder, registries, storage and UI. Bundling also changes installer requirements | Out of scope |

Wärmewacht already documents an Aquarea profile. The upstream
[profile](https://github.com/waermewacht/integration/blob/v0.23.3/custom_components/waermewacht/profiles_heishamon.py)
targets the HACS `aquarea` entity registry and uses energy integrated from power.
Its documented live fixture is a J-series unit, not evidence that the Cockpit's
L-series data or a Shelly meter have the same accounting boundary. Start with
HeishaMon Extra on the Cockpit, validate on a sanitized L-series recording, and
enable other mappings only when their semantics are known. Compare with
upstream's pure `runs.py`, `energy.py` and selected diagnostic rules, not with
Home Assistant internals or its cards.

## Proposed navigation beyond the implemented scope

Add **Diagnose** as one optional main tab, immediately after **Verlauf**. Use
**Wärmewacht** as a visible source credit in the module heading, not as the name
of an apparently official port. Enable the tab under **Einstellungen → Diagnose**.
Existing installations are unchanged until enabled. A small optional diagnosis
card in the existing **Übersicht** links to findings. No extra top-level tabs.

| Subtab | User question | 2.0 contents |
| --- | --- | --- |
| **Anlagencheck** | Is something worth investigating? | Findings sorted by significance, plus coverage status, observed value, reference or threshold, and links to matching dates in Verlauf/Ereignisse. Initial checks for short cycling, intervention by the backup heater when telemetry supports it, and data gaps. |
| **Effizienz** | How efficiently was heat delivered for the period? | Separate period performance factors (AZ) for heating and hot water, heat and electrical energy totals, source and accounting boundary. Heating AZ by outdoor temperature if samples qualify. Combined AZ only when standby, auxiliary use and defrost treatment are known and the boundary can be stated truthfully. |
| **Takte & Abtauung** | How often and for how long did it run or defrost? | Starts, runtime, duration per run, short runs, stops and pauses, and distinct defrost events, with timeline and links to the existing series. An open run or a partly observed event is identified as such. |
| **Warmwasser** | Which charges were inefficient or used the backup heater? | Detected charges with duration, temperatures, energy and AZ if sufficient data are available. Separate ordinary, observed sterilization and unclassified loads. |
| **Heizlast & Heizkurve** | Is there sustained evidence of optimization potential? | Candidate for 2.1, not a blocking 2.0 feature. Energy signature, estimated heat load and evidence on room comfort and throttling. Link to the read-only view of the existing Heizkurve. No duplicate control surface. |

Further 2.1 candidates are a lift-adjusted efficiency check, pressure trend,
Carnot quality factor and a previous-season comparison. Rank them once the
installation's data completeness is known. Costs, PV/battery attribution and
gas comparisons belong to a separate accounting slice, not to the 2.0 AZ.

Show **Datenbasis & Methode** consistently within the subtabs, not as another
main tab. It lists actual source, observation window, valid versus expected
coverage, excluded intervals and reason, and rule/method version. Use existing
chart patterns and language/theme support. Keep the date range in links and use
separate labels and icons for normal, anomalous and not assessable. A normal
finding is only possible if the rule has sufficient data.

## Measurement and rules contract for subsequent slices

| Area | Source and calculation | Explicit limits |
| --- | --- | --- |
| Operating phase | Use recorded valid compressor frequency plus operating mode and three-way valve. Use recorded defrost flag and sterilization flag where present. | Disagreeing signals or lost coverage mean unknown. A mode change while the compressor runs is one run. Never infer a start from a retained message, first on-state after startup, or unobserved gap. Bound duration with observed edges and mark uncertain portions. |
| Thermal/electrical energy | Integrate matching, recorded-valid HeishaMon Extra power pairs over actual covered seconds, split at day/window and source boundaries. Show electricity and heat in kWh. Compute AZ as sum of heat divided by sum of electricity over the same valid intervals. | Never average point or daily COP values to obtain a period AZ. No bridging gaps or sample-period transitions by assumption, no division by zero, no zero-filling unknowns, no retroactive mode allocation for unsegmented imports. The current Cockpit COP tile, COP chart and energy APIs stay unchanged. |
| Alternative electrical power | Use the configured, historically recorded heat-pump and heater sources with versioned provenance. For example, Shelly channel C for heat pump and A for heater in the reference setup. | Verify physical channels and whether heater electricity is already in the heat-pump meter. Heater state is not measured heater energy. If sources are missing or the thermal boundary excludes heater heat, display heater usage separately and do not claim a system-level AZ. No silent fallback or double counting across sources. |
| Standby, cooling, defrost | Keep standby and cooling separate from the per-mode heating/DHW ratios. Display defrost occurrence and duration independently from net thermal loss. | Do not pretend a positive-only power stream represents net defrost heat. A view calculated from valid heating/DHW intervals is a scoped AZ and not automatically an annual/system AZ. Mixed or incompatible historical sources appear in separate segments. |
| Hot water | Detect actual charging intervals through mode and valve state. Attribute heater and sterilization evidence only when observed. | Entering the observation window mid-charge gives an incomplete event. Missing sterilization data is neither “no sterilization” nor grounds for a heater alert in an ambiguous charge. |
| Outdoor comparison | Rank heating records by outdoor temperature, with source, sample count, heat and coverage per bin. | Do not equate different weather, flow targets, accounting boundaries or heating seasons. A lower raw AZ is not itself a health finding. Prior-season normalized alerts require a separately validated baseline and may follow 2.0. |

Use the Cockpit sampling schedule (5–300 seconds) and recorded quality. Live
freshness rules remain specific to live COP; see the implemented contract in
[Diagnostics](DIAGNOSTICS.md). Coverage means covered valid duration / expected duration for the
specific metric, not merely successful MQTT receipts. Store times in UTC and
slice days using the installation's displayed time zone, including 23- and
25-hour days. For each check expose a stable rule ID, status, evidence period,
threshold with units, coverage, reason code, and supporting series or events.
Preserve distinctions between recent incomplete periods, insufficient data,
source incompatibility and measured zero. Set initial rule thresholds from
upstream or documented Cockpit design assumptions after the reference spike.
Do not silently treat thresholds as universal faults, and do not add a blanket
system score. v2.0 findings are local and advisory, with suggested inspections
only. There are no device commands, automatic recommendations applied to the
device, MQTT publications from this module, cloud, or external notifications.
Defrost counts are descriptive, not a generic fault threshold. Use only fully
observed runs for short-run counts and fully observed pauses for minimum pause
statistics. The implemented finding covers assessable compressor runs of all
operating modes, with defrost-related starts excluded; it is not heating-only.
Threshold and time window appear beside the result. A sample with missing
compressor data shows the gap, not “Keine Auffälligkeit”.

Upstream method references are the
[developer documentation](https://github.com/waermewacht/integration/blob/v0.23.3/docs/ENTWICKLUNG.md)
and [health-check design](https://github.com/waermewacht/integration/blob/v0.23.3/docs/GESUNDHEITSCHECK.md).

## Technical design

- **Domain** — Pure, deterministic C# models and functions for phase/run
  tracking, energy accounting and findings. Keep original provenance and
  document where the Cockpit differs from upstream for gap handling and meters.
- **Application** — A diagnostic use case reads normalized observations through
  a narrow history interface and returns bounded results. Carry metric, units,
  period, provenance, coverage and status through to the UI. Reuse existing
  time, freshness, operating mode and source-generation semantics. Compare
  with `IHistoryStore`, `HistoryEfficiency.cs`, `HistoryDailyEnergy.cs`,
  `HistorySampling.cs` and `HistoryAnalysis.cs` before extracting helpers.
- **Infrastructure** — Stream selected SQLite measurements instead of loading
  all raw history into memory. Reuse reliable existing aggregates only where
  their definitions match. Begin with no history-table migration or rewrite.
  Time-box and cancel historical queries, and cap/bucket long periods. If
  performance requires caching, use derived cache keyed by source, period and
  method/settings version and keep it disposable. A disabled or failing
  module must not block ongoing recording, readiness or the rest of the UI.
- **Web** — Add read-only resources such as
  `GET /api/v1/diagnostics/findings`, `/efficiency`, `/cycles` and `/dhw-charges`
  under the same prefix. Validate range and supported queries server-side,
  honor existing history access, and use existing admin authorization for
  configuration. Render with the existing React navigation, history drill-down
  and chart components. No new control endpoint or writable MCP tool. Avoid
  generic provider APIs, Python or a new runtime dependency in 2.0.

## Delivery sequence and acceptance

### Reference cases for cycles and defrost

A read-only check of a local MQTT-history backup confirmed all four reference
cases on the reference Aquarea L installation. The recorder used 30-second
slots. The following relative examples capture the observed transitions
without copying the source history into Git. Recreate them as synthetic test
fixtures. Edge times below refer to recorded slots, not sub-slot device times.

| Case | Fixture shape at 30-second resolution | Expected result |
| --- | --- | --- |
| Heating start | Observed off, then 17 min of heating, then defrost with the compressor still running. | One observed compressor start. Entering defrost does not start a new compressor run or end the current one. |
| Hot water without compressor stop | Heating switches directly to an 11 min 30 s DHW phase through the operating-mode/valve evidence. Defrost follows while compressor frequency is still positive. | A separate DHW phase with an observed entry and exit, zero additional compressor starts, and no fabricated complete DHW charge if the observed exit is only an interruption by defrost. |
| Fully observed defrost | Heating, an 8 min flagged defrost, then heating again. Compressor remains positive at both transitions. | One defrost lasting 8 min, zero additional compressor starts. Do not infer net defrost heat from the flag or a positive-only thermal-power channel. |
| Recorder restart and gap | A positive compressor reading, one missing 30 s slot, and a positive reading at +60 s. A recorder-start event falls between the readings. | No counted start or stop across the gap. Show the uncertain interval. Exclude the affected run from complete-run duration and short-cycle statistics rather than treating it as fully observed. |

Use fresh, valid, non-retained observations. Also test the same phase shapes
with stale, retained or missing data at each boundary. An observed recorder
restart is not evidence that the heat pump or its compressor restarted.

| Slice | Deliverable | Exit condition |
| --- | --- | --- |
| 0 — Reference and data spike | Lock upstream tag/commit. Map Cockpit telemetry, review previous COP and sampling work, and compare selected calculations with pinned upstream fixtures and license inventory. | Produce one trace each for heating, DHW, defrost and a restart/gap. Confirm which HeishaMon L/Extra and optional external inputs are actually present. Record intentional upstream deviations and the expected output of each fixture. Do not promise metrics that fail the data check. |
| 1 — Operation | Diagnose shell, data basis, cycles and defrost, first actionable finding and credits. | On → heating → DHW → off yields one start. First sample on and a gap create no invented starts. Distinct defrost edges are linked to history. Feature disabled means unchanged experience. |
| 2 — Efficiency and DHW | Scoped AZ, source attribution and DHW diary; heater evidence when supported. | Independent values agree with reference math and example traces. When equal-duration periods have 3/1 and 12/6 kWh, total AZ is 15/7, not 2.5. Missing/mismatched sources omit inappropriate metrics. Isolated or incomplete charges do not generate false alerts. |
| 3 — Release candidate | End-to-end UX, migration/backup exercise, performance proof and package/credits review. | Regression and simulator tests pass. Show cold/mild periods, missing readings, source changes and the actual scope of computations. Prove upgrade on a copy of 1.2.3 data and rollback from pre-update backup. No live device operation. |

Start each behavior slice with focused cases. Unit tests cover running state,
ratio, caps, source changes, 23/25-hour days, and gap boundaries. Integration
tests cover SQLite, default-off/opt-in settings, authorization, read-only
behavior, old data and query cancellation. Use the existing simulator-only
Playwright configuration, with a matching E2E filename such as
`waermewacht.dashboard.spec.ts`, for keyboard navigation, desktop/mobile,
missing-data and chart drill-down. Compare resource usage on a long disposable
history set against 1.2.3, including Raspberry Pi-class target or representative
hardware where available. Establish explicit latency and memory budgets in the
spike with measured baselines. Do not change data retention just for diagnosis.

Release gate: build `Cockpit.slnx`, run relevant unit/integration tests,
`npm run build` and simulator E2E. Refresh ordinary and runtime-specific NuGet
locks across the project graph and the npm lock if frontend metadata changes.
Run `dotnet restore Cockpit.slnx --locked-mode` and, for each of `win-x64`,
`linux-x64`, `linux-arm64` separately, run:

```powershell
dotnet publish src/Cockpit.Web/Cockpit.Web.csproj -c Release -r <runtime> --self-contained true -p:RestoreLockedMode=true -p:NuGetLockFilePath=packages.<runtime>.lock.json -m:1 -p:BuildInParallel=false
```

Keep the CI runtime matrix synchronized and smoke-test the Docker package with
an isolated data volume. These packaging checks don't prove execution on
physical target hardware. Update [the supported-version table](../SECURITY.md)
without removing existing supported versions. Review release notes, credits
and installation documentation before any tag or publication. This proposal is
not authorization to release, deploy, publish or operate a device.

## Credits and upstream cooperation

Place two permanent links directly in the Diagnose area and under
**Über → Danksagungen**. Label them **Wärmewacht auf GitHub** and **Wärmewacht
ausprobieren**. Include both links with the credits in the README and release
notes. Suggested German text:

> Die Wärmepumpen-Diagnose im HeishaMon Cockpit baut auf Ideen und ausgewählten
> Verfahren von **Wärmewacht** auf. Danke an **@n42net** und alle Mitwirkenden
> für ihre Arbeit und dafür, dass sie ihre Methoden offen dokumentieren.
> Wärmewacht ist das eigenständige Original für Home Assistant. Die
> Cockpit-Umsetzung wird unabhängig davon gepflegt.

### Official Wärmewacht pages

| Page | Where to link it |
| --- | --- |
| [Wärmewacht on GitHub](https://github.com/waermewacht/integration) | Diagnose, Über, README and release notes |
| [Wärmewacht interactive demo (German)](https://waermewacht.github.io/integration/?lang=de) | Diagnose, Über, README and release notes |
| [Wärmewacht GitHub organization](https://github.com/waermewacht) | Credits and documentation |
| [Upstream contributors](https://github.com/waermewacht/integration/graphs/contributors) | Credits and documentation |
| [Upstream MIT license at v0.23.3](https://github.com/waermewacht/integration/blob/v0.23.3/LICENSE) | Credits and documentation |

These are ordinary external links. Do not embed the demo or load external
assets when rendering Diagnose.

The [manifest](https://github.com/waermewacht/integration/blob/v0.23.3/custom_components/waermewacht/manifest.json)
lists @n42net as code owner. The license names **Copyright (c) 2026 Wärmewacht
contributors**. If source, substantial translated portions or fixtures are
redistributed, preserve the complete upstream MIT notice, list ported
files/rules/fixtures and their upstream commit in
[`THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md), and verify inclusion in
the shipped packages. Add project/source credits even where the Cockpit uses
an independently implemented idea. If the port takes only inspiration, adjust
the public wording to avoid claiming code or methods not actually ported.
Wärmewacht attribution does not replace the Cockpit's MPL-2.0 notice.

Use Cockpit visuals by default. Don't reuse upstream logos or suggest
endorsement. Offer maintainers the opportunity to review terminology or shared
test cases before public release, and contribute reusable findings or fixtures
upstream if appropriate, with separate approval for external contact.

## Current diagnostic contract and deliberate upstream differences

See [Diagnostics](DIAGNOSTICS.md) for the consolidated current rules. It replaces
older intermediate descriptions of heating-only short-run filtering, strict
historical COP gates, unassigned different-mode transitions and retained runtime
through long outages.

Compared with pinned Wärmewacht v0.23.3, the Cockpit additionally persists the
start classification in its replayed run model and excludes defrost-related
starts from short/critical and rolling-hour assessment. Shared short-mode
inference uses unique heat-channel evidence before the following-mode fallback;
long unknown blocks are excluded from runtime totals. These are explicit Cockpit
rules, not claims that the pinned upstream already implemented them.

Regression coverage includes active defrost with missing compressor values at
300/330-second boundaries, and a narrow selection deep inside a DHW-origin
defrost whose prior tank-valve evidence has no operating-mode value. A known
Tank valve identifies DHW without requiring that optional mode value.
