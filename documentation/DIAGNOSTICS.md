# Historical diagnostics

The [temperature-standardized A/B comparison design](WEATHER-NORMALIZED-COMPARISON.md)
documents the implemented reference calculation for up to 90 completed days
per period, with separate electrical sources. Concept documents are written in English.

This describes the diagnostics available in release 1.3.0 (beta). Enable **Settings → Diagnostics
→ Show Diagnostics tab** to display **Diagnose - beta** in the current browser. The
views **Anlagencheck**, **Takte & Abtauung**, **Effizienzanalyse** and **Warmwasser-Ladetagebuch** read recorded measurements;
they do not change heat-pump settings, recording or live COP calculations.

## System check

**Anlagencheck** groups four selected-period checks, ordered by evidence significance: warnings,
limited coverage, not assessable, observations, then checks with no observed
anomaly. Each card has its own status, time basis, coverage, reason code,
versioned rule and matching history links. There is no overall system score.
Empty history never produces an all-clear. A completed regular run is not
required for a positive finding when sustained operation is independently
proved from recorded states, as described below.
Default selection is the last 24 hours; at most 7 days can be selected.
Clicking **Diagnose - beta** opens **Anlagencheck**, including when returning from
another diagnostic view or clicking the already active main navigation item.
The cycling check is labelled **Taktverhalten**. Human-readable evidence,
limitations and reasons appear directly with the verdict; internal rule IDs,
method versions, reason codes and source identifiers are available only under
the collapsed **Technische Details**. The sibling diagnostic views also keep
their method identifiers under that label.

Cards distinguish the verdict from data quality. The heading first states the
result for assessable portions, followed by parenthesized limitations and their
concrete reasons: missing duration/coverage, inferred runtime or operating mode,
unknown heater energy or unavailable heater flags. A green check and **Positiv**
badge identify a positive scoped result, a red warning and **Negativ** identify
an evidenced warning such as a system outage, and a blue information symbol and
**Neutral** identify observations or missing assessment evidence. These colors
are supported in all themes and are accompanied by text and symbols.

Thus a partially recorded off heater signal can read "Kein aktives Heizstabsignal
beobachtet (eingeschränkt beurteilbar: Heizstabsignal während 00:19:30 unbekannt)"
in green, without claiming that the heater was off during missing time. Active
heater use stays blue, not a fault. Defrost-only time without a sustained
non-defrost running segment remains blue. Energy judged traceable for recorded valid pairs does not
certify meter calibration or a complete system balance. The API's existing
coverage and energy accounting remain unchanged. Category headings are larger
and bold; the scoped verdict and its parenthesized limitations follow beneath.

- **Cycling** reuses `compressor-short-runs` method 4 without new thresholds.
  Counts describe the selected period, while the independent warning assessment
  always covers the rolling 24 hours ending at the observed window end. Both
  windows are stated. More than 3 starts/hour or at least 3 critical runs under
  6 minutes trigger attention; defrost-related starts and runs are excluded.
  The selected-period short-run display threshold remains 10 minutes here.
  The system check additionally uses `observed-operation-v2`: at least 10 minutes
  of original valid non-defrost compressor running states in one observed chain,
  clipped to the selected window and current time. Recorded defrost interruptions
  pause this counter but add no qualifying time. Unknown compressor/defrost
  states, physical gaps and regular off states reset the current chain, but do
  not erase an already proven long segment. Individual regular stops therefore
  do not prevent this positive finding when no regular short runs or warning
  are present. The displayed stop count remains explicit. Total daily
  runtime and inferred runtime cannot provide this evidence.
  With this evidence, no regular short runs and no existing warning, the card
  is green **Keine kurzen Takte im beobachteten Betrieb**, even when there are
  no completed assessable regular runs. All-off, defrost-only and sub-threshold
  open portions do not qualify. Gaps and incomplete bounds stay explicit in
  the title. Existing warning triggers and observed regular short runs retain
  priority. The cycle statistics themselves, including defrost-start exclusion,
  are unchanged. The additional finding/history link covers the selected
  evidence window; the separately labelled warning window remains rolling 24h.
- **Operating data** separates system outages, derived compressor runtime,
  unknown compressor state and unknown operating mode. Unknown durations may
  overlap and are not added as independent exclusions. Long outages remain
  outside runtime totals. Derived runtime or incomplete coverage prevents a
  fully measured/normal status for this check.
- **Energy completeness** uses the existing heating/DHW balance and original
  source-generation metadata. Non-accounted time is shown with its recorded
  exclusion reasons. Active cooling is intentionally outside this balance, not
  automatically missing telemetry. Energy-pair coverage differs from operating
  data coverage. Unknown auxiliary energy and inferred energy modes remain
  explicit; no missing energy is filled. A low AZ alone is not a fault finding.
  Links offer both heat channels and the applicable electrical source channels.
- **Reported auxiliary-heater use** integrates only valid non-retained
  `internalHeaterState` slots, clipped to their recorded sampling period and the
  selection. It never bridges a missing slot. It separates active time during
  heating, DHW, defrost and unassigned context, plus unknown signal time. First
  and last active bounds do not imply continuous activity between them.
  Positive meter baseline power does not establish an active heater. Measured
  auxiliary-channel energy over valid energy pairs is shown separately from
  reported on-time. Active use is an observation, not an excessive-use alarm.

The system check offers inspection hints for matching measurements, recorder
connections and heater settings. It does not diagnose hardware faults, change
settings or issue commands. Two additional independently loaded heater cards
use their own qualified windows and cohorts, as described below. Open or
unclassified hot-water charges do not create heater fault alerts.

`GET /api/v1/diagnostics/findings` accepts timezone-qualified ISO-8601 `from` and
`to`, whole-second boundaries and at most 7 days. It uses existing history
authentication, readiness and cancellation handling. The result method is
`plant-check-v2`, with four bounded findings and separate original-state
operation evidence; no history-table migration is
required. Existing cycling and normalized power streams are reused, with a
30-second overall deadline and the existing 15-second cycling-query deadline.

## Starts, runs and defrost

Every observed compressor off-to-on transition remains a real start. A run
already running when first observed is not a new start. Changing between heating,
hot water, cooling and defrost without a compressor stop remains one run.
Defrost events are counted separately from compressor starts. Do not assume a
fixed number of starts per defrost.

A start with recorded defrost active is marked as **abtaubedingter Start** and
remains in total starts and runtime. Its whole run is excluded from short/critical
assessment, even when it subsequently heats. Conversely, an ordinary heating
start remains assessable if its run enters defrost later. Missing raw defrost
evidence holds the last true state for at most 300 seconds from the first unknown
reading; a known false value cancels it immediately. Derived activity does not
override this start classification.

The selectable **minimum runtime** is a comparison threshold for completed
compressor runs of every operating mode, excluding defrost-related starts. The
default is 10 minutes; the API accepts whole minutes from 1 to 60. A run exactly
at the threshold is not short. The selection affects this analysis only.

The independent Wärmewacht-style warning examines the last 24 hours: more than
3 assessable starts within any hour, or at least 3 critically short runs under
6 minutes. Changing the selectable threshold does not change those warning
limits. Defrost-related starts are excluded from both warning criteria.

Only completed runs with an observed start and without a compressor observation
gap over 300 seconds enter short/critical or completed-run duration statistics.
Duration statistics retain certain completed defrost-started runs, whereas the
short-run denominator excludes them. The detail list contains at most 50 recent
ended runs, including their uncertainty and start markers; counts cover the full
window. Open and clipped runs must not be interpreted as additional completed
runs. Starts use the selected window; completed-run assessment uses the run's
end, while the warning retains its separate rolling-24-hour window.

## Operating modes, short unknown sections and system outages

Recorded valid, non-retained values determine historical state. A positive
defrost flag identifies defrost when the compressor observation is known. Tank
valve means hot water; Room means cooling in operating modes 1/5/7 and heating
otherwise. A missing operating-mode value does not erase a known Tank valve or
replace a Room valve's default heating classification. Missing compressor data
remains a gap even if the defrost flag is still true.
A short recorded defrost event can still be displayed independently of compressor
coverage; it does not establish compressor runtime. A long outage takes precedence.

The two views share the following assignment for a contiguous unknown-mode or
missing-data block of **at most 300 seconds**, bounded by active modes:

- A valid recorded defrost flag retains defrost for its section even if the
  compressor value is missing; inferred compressor time is labelled accordingly.
- Equal neighbouring modes assign that mode.
- Between defrost and another mode, assign the other mode; between defrost on
  both sides, assign defrost.
- Otherwise prefer a unique valid measured heating/hot-water heat channel that
  matches a neighbouring mode: one positive value up to 50 kW and the other zero.
  Missing, retained, invalid, both-positive or both-zero values provide no hint.
- Without such evidence, assign the following mode. Off or missing neighbours
  leave the block unassigned. Known sections are never overwritten.

The entire contiguous block, not each sample separately, determines the limit.
Longer blocks become **Systemausfall – Laufzeit unbekannt**. Their whole duration
is excluded from compressor and mode runtimes and held defrost duration; actual
runtime inside them cannot be reconstructed. Full context is classified before
clipping a historical window. This does not invent observed starts or stops.

Compressor gaps over the tracker tolerance also make the affected run uncertain.
Raw quality gaps remain visible even when mode is derived.
The maximum displayed timeline is 2,000 sections; totals use all sections before
that limit. Derived labels state the reason: heat channel, matching neighbours,
following mode or the defrost transition rule.

## Runtime totals and presentation

Measured and derived runtimes are disjoint: their sum equals total compressor
runtime. Derived per-mode durations are already included once in heating, hot
water, cooling and compressor-during-defrost totals. Never add them a second
time. Excluded system-outage duration is shown separately. General quality-gap
counters overlap other quality categories and must not be added as independent
runtime categories.

Defrost-event duration may include compressor pauses. It is distinct from
**compressor runtime during defrost**, which is already part of total compressor
runtime. A partly observed run's full wall-clock duration must not be used to
fill the outage-excluded runtime totals.

Diagnostic durations use **hh:mm:ss** throughout totals, tables, run details,
coverage and exclusions. Hours do not wrap at 24. Mean durations round to the
nearest whole second; missing values remain unknown. Threshold controls remain
in minutes. Below 40rem, the runtime table uses one vertical group per mode with
labels for measured, derived and total values.

## Energy accounting and performance factors

Method **waermewacht-energy-v4** integrates recorded watts using a left-hand sum
over consecutive compatible sampling slots. Period AZ is total measured heat
divided by total associated electricity, never an average of point or daily COP.
It uses recorded quality without adding live COP's 200 W, 120-second receipt-age
or 60-second pair-skew gates. Each power stream is limited to 50 kW.

Heating and hot-water AZ use running plus measured auxiliary-heater electricity,
excluding standby. The combined heating/hot-water balance additionally includes
standby electricity from all modes. Cooling running electricity and cooling heat
remain outside that combined heating/hot-water balance.

Defrost electricity belongs to the preceding known energy mode, falling back to
heating when no prior mode is known. Historical selection inside a long defrost
retains the preceding Tank-valve hot-water context even when its optional
operating-mode reading is absent. Defrost and auxiliary electrical subtotals are
already included, not extra amounts to add. No auxiliary heat or negative defrost
heat is fabricated from positive-only channels.

Short derived activity selects the original mode-specific heat/electric channels
using the shared rules above. **No missing watts, missing energy or absent slots
are interpolated.** Inferred mode can therefore add runtime without adding usable
energy. Gaps, invalid source/power and unresolved activity remain exclusions.

Historically selected electrical source and configuration generation are shown
with their own periods and subtotals. Valid source periods are summed, with no
silent fallback from an external meter to HeishaMon Extra. External heat-pump and
heater meters require separate compatible physical measurement boundaries.
Unknown heater electricity is reported as an incomplete balance rather than
estimated from an on/off flag or rated power.

A ratio is displayed only with positive heat and electricity and at least the
configured electrical minimum (default 0.5 kWh). Measured energy remains visible
below that threshold. Valid energy time over the full selected window and valid
pairs over assigned operating time are separate coverage measures. Coverage is
floored to one decimal so partial data cannot appear as 100%. Partial coverage or
unknown auxiliary energy keeps a visible partial-balance notice. These values
describe the observed scope, not a complete annual/system balance.

## Hot-water charge diary

**Warmwasser-Ladetagebuch** detects individual active DHW charges independently
of compressor starts. A heating-to-DHW transition without a compressor stop can
therefore start a charge. Tank-valve standby alone does not. A known transition
to heating/cooling or known idle with no thermal delivery or heater activity
ends it. DHW-origin defrost remains part of the charge, including its observed
compressor pauses; an unrelated heating-origin defrost creates no DHW charge.

The diary uses the same streaming phase assignment and energy observations as
the period-efficiency view. Short unresolved gaps up to 300 seconds can keep a
charge together but are marked incomplete; longer gaps terminate an uncertain
portion and a later DHW portion starts without a claimed observed beginning.
Missing data at the end of a selection never extends a charge over a long
outage. Selecting inside an existing charge or its defrost displays only the
clipped, explicitly partial portion. Derived boundaries are not observed edges.

Each entry shows start/end, elapsed duration in the selected window, reliably
assigned duration, start/end/highest tank temperature and maximum minus start
temperature in kelvins. Times use hh:mm:ss. Charge duration is distinct from
compressor runtime: it includes the associated defrost and any explicitly
marked short uncertain portions. Unobserved temperatures remain unknown; a
selected partial charge does not invent an original start temperature.

The charge balance integrates original, valid power pairs. Its AZ is heat /
(running electricity + measured heater electricity), without standby. Defrost
electricity is already part of that balance. No delayed-counter allowance is
applied to timestamped power. The per-charge minimum is **0.2 kWh**, following
Wärmewacht's `charge_ratio`, rather than the period view's 0.5 kWh. Below that
minimum, energy remains visible and the ratio stays unknown; a fully observed
low-energy charge is not falsely labelled incomplete. Aggregate AZ uses summed
energy across all detected portions, not a mean of charge ratios.

Measured heater energy is separate from the on/off heater signal. An active
signal cannot fill a missing meter value. Unknown auxiliary energy, invalid
powers and gaps remain visible as partial balances. Sources and their recorded
configuration generations can be inspected per charge.

The optional `sterilizationState` (HeishaMon TOP69) distinguishes a reported
sterilization from a normal or unclassified charge. Missing flag coverage remains
unknown; high tank temperature alone does not establish sterilization. A reported
flag is not proof of hygienic disinfection. No charge creates an automatic device
command, heater recommendation or fault alarm.

At most the latest **100 entries** are displayed, newest first. Counts, measured
energy and aggregate AZ use all detected portions in the selected window. Empty
history is not evidence that no charging occurred. Each entry links to the
existing tank-temperature history chart. The layout fits mobile screens and the
texts are available in all six application languages.

## Energy-based heater checks

Two additional Anlagencheck cards adapt the thresholds in Wärmewacht v0.23.3
`health.py`, `charges.py` and `curve.py`. The configured auxiliary electricity
meter in this installation was confirmed to measure the internal heater reported
by `internalHeaterState`. These checks require that physical match; they do not
cover an additional external tank heater. Both require original valid measured
auxiliary and compressor power pairs from the alternative MQTT source, with the
same recorded configuration generation. A flag, or HeishaMon Extra's inferred
zero when the flag is off, cannot supply a missing meter reading.

Only auxiliary electricity with a known active internal-heater flag and known
inactive raw defrost flag contributes to warning energy. Pure auxiliary
defrost electricity and auxiliary-channel consumption with the flag off are
shown separately. Unknown flags leave energy unclassified. No nominal heater
power, baseline subtraction or delayed-counter allowance is applied. Existing
energy/AZ calculations remain unchanged, including defrost and off-signal
auxiliary consumption. Source/generation changes prevent a combined energy verdict;
technical identifiers remain collapsed. Missing or excluded evidence produces
scoped titles with concrete parenthesized limitations. Data loading is separate
from the original four cards and failures can be retried.

Both cards independently observe the recorded internal-heater flag over their
entire card window: all seven completed calendar days for the weather card,
and all 30 elapsed days for the DHW card, including energetically excluded
portions and reported sterilization. At least one valid recorded flag interval,
with no observed active interval anywhere in that window, permits a green
**Kein Heizstabeinsatz in belegten Abschnitten beobachtet**, even when the energy
comparison is unavailable due to source configurations, weather, missing meters
or insufficient charges. A warning or proven active heater energy takes priority.
Any observed active flag prevents this additional no-use finding; it does not
by itself establish excessive use. No valid flag evidence remains neutral.

This is a scoped signal finding, not a reconstruction of missing energy or an
all-clear for unknown periods. Flag coverage, active time and unknown flag time
are shown separately in hh:mm:ss; missing flag time also limits the heading.
The energy comparison remains independently labelled and colored with its own
unchanged cohort, thresholds, exclusions and source limitations. Different
recorded configuration generations are described as such; they do not prove a
physical meter replacement or heater use. A cross-generation percentage stays
undefined. The API's existing per-card Status/ReasonCode still describe the
energy assessment; new Signal evidence supports the separate displayed verdict.
Neither source changes nor gaps are hidden by a positive signal finding.

**Heater in mild weather:** seven complete Europe/Berlin calendar days before
the local date of the selected end, excluding that date, irrespective of the
selected start. Real 23/25-hour days are retained. The outdoor daily mean is the
mean of recorded hourly means. A day needs at least 20 hours of actual valid
recorded temperature duration and a mean of at least **5 °C**; sparse samples
across 20 hours do not qualify. Energy uses only jointly covered original
weather, meter, mode, heater and defrost intervals. Heating-only heater use is
counted even when the compressor is stopped. DHW and cooling are excluded.
At least **2 kWh** proven non-defrost heating-heater electricity is red, even on
one qualified mild day. Below 2 kWh, green requires at least **three** qualified
mild days with measured heating heat and complete joint context for their
weather-covered time. Otherwise the card is blue. Unknown time outside those
covered intervals and excluded days stay visible even for a green result.
The day details show mean, temperature duration and separate electricity
partitions; charts link to outdoor temperature, auxiliary power and heater flag.
This measured-duration qualification is deliberately stricter than upstream.

**Heater during normal DHW charges:** all charges ending in the **30 elapsed
days** before the selected end are assessed, with one additional day of start
context. The diary's 100-detail limit does not truncate this cohort. Observed
start/end, complete electricity pairs, known heater/defrost flags and known
non-sterilization status are required. The recorded TOP69 sterilization flag,
not a 60 °C temperature fallback, separates reported sterilization. Unknown
sterilization is excluded. Derived modes with intact original power pairs may
qualify; missing temperature alone does not exclude electricity evidence.
The diary's stricter display status is therefore not the cohort filter.

The ratio is **100 × summed proven non-defrost heater kWh / summed total charge
electricity kWh**. The denominator retains compressor running electricity and
all measured auxiliary electricity, including defrost and off-signal baseline,
without standby. This is a ratio of sums, not the average of charge ratios.
At least **10** qualified ended normal charges and **0.2 kWh** total input are
required. The minimum applies to the whole cohort, not each charge. Strictly
**more than 10%** is red; exactly 10% or less is green. Otherwise the card is
blue. Incomplete charges are excluded in full from both sums, with reasons.
Reported sterilization counts and fully evidenced electricity are separate;
unmeasured sterilization charges are counted as incomplete, never zero-filled.
No missing energy is reconstructed. Compared with upstream this intentionally
uses stricter complete-charge evidence and the recorded sterilization signal.

`GET /api/v1/diagnostics/heaters?to=<ISO-8601 with timezone>` uses whole seconds,
existing authentication/readiness/error handling, a 30-second cancellation
deadline and the existing bounded-reader semaphore. Historical ends are
supported; future ends are clipped to now. It streams at most 31 days without
writing samples or caches and returns seven weather rows plus bounded aggregate
charge evidence (`heater-checks-v2`, `heater-mild-weather-v1`,
`heater-normal-dhw-v1`). It sends no device commands.

## Outdoor temperature profile (one period)

Under **Effizienzanalyse**, choose **Außentemperaturvergleich**; **Zeitraumbilanz**
retains the existing heating/DHW/combined view. The profile defaults to the last
30 completed Europe/Berlin calendar days, excluding today. Shortcuts select
7, 30 or 90 completed days; a custom 1–90-day window is also supported. Dates
are inclusive in the form;
the displayed timestamp range and API end are exclusive. The actual profile
window is visible and is separate from the balance view's hourly selection.

Daily outdoor means choose fixed **2 °C** classes, left inclusive/right
exclusive: −0.5 °C belongs to [−2, 0), exactly 0 °C to [0, 2). There is no
instantaneous-COP binning and no automatic merging of sparse edge classes.
Hourly means use actual recorded weather duration; the daily mean is the mean
of those hourly means. At least **20 recorded hours**, not merely twenty sparse
samples, qualify a day. Valid outdoor readings are −35…45 °C. Real 23/25-hour
days and recorded sampling periods are preserved without interpolation.

For each source/configuration and class, AZ is summed measured heating heat /
summed running electricity plus all measured auxiliary-channel electricity,
including off-signal baseline. Heating-origin defrost remains included; DHW,
DHW-origin defrost and active cooling do not enter heating classes. Primary
standby electricity remains outside heating AZ and is shown separately over
the entire window. The outdoor view's **Davon Abtaustrom** is the part already
charged to heating input (running primary plus auxiliary), excluding any
primary standby during a defrost compressor pause. It is not the broader
legacy period DefrostElectricalKwh subtotal and must not be added again.
Positive-only thermal channels do not supply negative defrost or heater heat.
A zero-heat day with valid heating electricity retains that input in its class.

Original neighboring power pairs, left-endpoint mode/source allocation and the
shared short-mode inference are reused. A known transition at the right boundary
does not discard the left interval. Complete auxiliary power is additionally
required for the new class quotient, so unknown heater consumption cannot make
the denominator look smaller. At least **0.5 kWh** per class/configuration and
positive heat are required for an AZ. One to six distinct heating days still
show measured AZ with **Kleine Datenbasis – eingeschränkt vergleichbar**.
Seven days alone do not certify representativeness or complete coverage. This
is a deliberate extension of upstream's seven-day ratio gate.

The result keeps three energy partitions: complete classed energy; complete
energy without adequate weather attribution; and known components of incomplete
measurements. The last two have no class AZ. An interval missing outdoor data
stays unclassified even when its day otherwise qualifies. Missing auxiliary or
primary/thermal pairs cannot silently enter the ratio. Unknown component values
remain null, not zero. Known incomplete components are observations rather than
a complete balance; their eligibility can differ from the existing period
integrator, which may reject the whole original power pair. No missing energy
is invented to force a reconciliation. Full known classed/unclassified heating
energy can be checked against the corresponding complete historical cohort.
Global partition summaries deliberately have no cross-source ratio.

Sources/configuration generations remain separate, with human-readable numbered
labels and their recorded date ranges. Generation changes do not prove physical
meter replacement or compatibility. Technical IDs stay collapsed. Standby-only
qualified days can contribute known zero-power intervals to global classed
coverage without creating a positive-energy class; bin durations need not sum
to the global assigned-mode duration. All durations use hh:mm:ss, including
hours above 24. Weather-window coverage, recorded assigned-heating time and
original-state uncertainty are distinct measures. Contiguous unresolved mode
records and physical gaps over five minutes form outages, including short
physical gaps inside that same block; missing defrost flag alone is not an
outage. Unknown durations may overlap and are not added.

A neutral profile chart uses fixed classes and separate source series without
interpolation or good/bad efficiency colors. Responsive class cards show energy,
days, pair coverage and derived/defrost duration. Each class expands into its
actual dates, daily weather/energy and explicitly day-wide exclusion reasons.
Day links open original outdoor, thermal, primary/auxiliary electrical and
compressor histories for that day; disconnected class dates are not presented
as one filtered continuous chart. All days and energy partitions remain
inspectable, with six UI languages and the existing themes.

`GET /api/v1/diagnostics/outdoor-efficiency?from=YYYY-MM-DD&to=YYYY-MM-DD`
accepts complete Berlin calendar dates, exclusive end, at most 90 days, no
current/future day. It uses existing history authentication/readiness/error
handling, request cancellation, a 120-second analysis deadline including
reader-slot waiting, the existing reader semaphore and a bounded source budget;
64 is a UI page size, not a calculation limit. Data is streamed from original
history or validated diagnostic day states. Only disposable `DiagnosticDays`
entries may be persisted; `DailyEnergy`, original samples and device settings
are unchanged. The method is **outdoor-efficiency-v2**. Weather normalization,
seasonal alerts and causal
efficiency judgments remain future work. The view does not change current period AZ, live COP or device
control behavior. There are no new dependencies or measurement schema changes.

### Two-period comparison / Vergleich zweier Zeiträume

Choose **Zweiten Zeitraum vergleichen** to compare A with an initially proposed
preceding period of equal length. A inherits the current single-profile dates.
Each period accepts 1–90 completed Berlin days; the UI's final day is inclusive,
the API end exclusive. **Vergleich laden** applies both inputs together.
Swapping inputs requires loading again. Different lengths, overlap and identical
periods are explicitly disclosed. Applied dates remain attached to the result;
failed/aborted loads never combine old and new sides.

Both profiles retain the same 2 °C classes, energy rules and three partitions.
Classed energy is not a weather-normalized whole-period saving. One-sided
classes remain visible. Meter identities use electrical source and generation,
never the locally numbered source ID. A common catalogue maps each side's IDs;
multiple sources require explicit pair selection. Other sources remain available
under each period's full evidence. Different generations are not merged or
given a shared AZ/difference claim. Same generation does not prove unchanged
physical metering. Class headings show observed AZ first and limitations next.

**Vorlauf-Ist** uses recorded `flowTemperature`; **Vorlauf-Soll (Anlage)** uses
recorded `mainTargetTemperature` (TOP7), not today's reconstructed heating curve.
Context covers confirmed active regular heating in complete class energy
intervals; compressor idle, defrost, DHW and cooling are excluded from these
temperature means without changing their existing energy treatment. Each
channel has its own time-weighted mean and recorded duration. Ist−Soll and the
paired means use only shared valid actual/target times. Percentages use that
active regular-heating duration, not calendar time. Context derived from an
assigned operating mode has its duration shown separately.

Historical quality must be valid, non-retained, finite and within 0…80 °C.
This is a diagnostic plausibility range, not a manufacturer limit. Each original
channel sample covers at most its recorded raster, cut by the next same-channel
sample. Missing samples are not carried over gaps or filled with zero. Additional
context timestamps only split context segments; they never alter original
energy pairs. Context absence leaves all AZ and energy partitions unchanged.

Individual temperature means remain visible with coverage. A summary of paired
flow differences B−A requires the same recorded configuration, at least 80 %
shared actual/target coverage and 3600 shared seconds on both sides, with no
unknown-activity duration in the eligible regular energy intervals. These are
diagnostic guide values, not statistical guarantees. Missing frequency cannot
shrink the coverage denominator into a misleadingly sufficient comparison.
No eligible active duration yields no percentage rather than 0 %.

Context notices distinguish unavailable data, no confirmed active heating,
unknown activity duration, shared coverage below 80 %, and shared measurement
time below 01:00:00. The latter shows the actual duration. For example, 100 %
coverage with 00:34:30 of readings is a short observation, not missing readings;
100 % coverage plus 00:00:30 of unknown activity names that uncertainty and
explains that coverage only refers to confirmed active operation. Simultaneous
limitations remain visible. `comparisonIssues` and class `reasons` carry these
annotations; the thresholds and AZ calculation are unchanged.

New analyses no longer omit energy at 64 configurations. `analysisComplete=true`
means that all available original observations in the requested range were
processed; it does not certify complete measurements. `sourceLimitSeconds` is
retained for older result compatibility and is zero for newly completed analyses.
Timeouts and exhausted resource budgets fail the entire request, never return a
successful truncated month. Real quality, weather and state gaps remain visible.

Deutsch: Alle vorhandenen Daten werden verarbeitet; fehlende Messwerte werden
weiterhin ausgeschlossen. Die Zahl 64 begrenzt nur die Anzeigeseite. Ein technischer
Abbruch liefert keine vollständigen Monatssummen. Echte Messlücken bleiben mit
Dauer und bekannten Teilenergien sichtbar.

Class cards show each period's energy, distinct days, mean/range of daily weather,
energy coverage, defrost share, derived duration and flow coverage. Day details
link to original outside/actual/target/energy/compressor channels. Missing energy,
small samples and context gaps have separate reasons. Similar weather classes,
lower flow or higher AZ do not establish cause, equal comfort or savings.

`GET /api/v1/diagnostics/outdoor-comparison?fromA=YYYY-MM-DD&toA=YYYY-MM-DD&fromB=YYYY-MM-DD&toB=YYYY-MM-DD`
returns profiles, shared source catalogue, class observations and reason codes;
method **outdoor-comparison-v2**. It uses existing history auth/readiness/error
handling, a single reader slot and a common 120-second budget including waiting
and both profiles.
Both profiles and their context read one deferred SQLite snapshot, sequentially;
identical ranges reuse one profile. Context reads are bounded at 1,100,000 rows
per raw period read; cached cold work uses at most five days per chunk.
Every configuration is processed; 64 configurations are shown per UI page.
Only disposable diagnostic cache states may be written after the read snapshot;
original measurements and device settings are unchanged. A timeout asks for
shorter ranges and never reports partial data as a complete comparison.
The responsive UI stacks A/B cards on narrow screens;
all six languages and existing themes are supported.

### Temperature-standardized reference

The comparison additionally returns `standardizations` for every source identity,
method **outdoor-standardization-v1**. Each source is assessed independently,
including when another source occurs on one side only. Only common bins with
at least seven heating days per side and eligible complete-pair energy ratios
enter the reference. At least two such bins and 80% of both known complete
classified heat and electricity on each side are required. A complete class
with positive electricity but zero heat blocks the overall reference, including
below the 0.5 kWh ratio threshold. Missing or unsupported classes are not filled.

The reference distribution is the equally pooled share of measured heat in
eligible bins from A and B. Reference electricity is the electricity required
for the same 100 kWh heat distribution; the standardized factor is its heat/input
ratio, not an arithmetic average of factors. Display these reference values
separately from source-scoped measured totals and factors. There is no combined
cross-source result. Measured classed totals include zero-energy recorded
intervals; source/bin counts do not prove complete-day exposure.

The UI shows heat/electricity coverage denominators, unsupported class energy
and duration, unclassified energy, incomplete known components and inferred time.
Unknown/outage times remain period-wide and may overlap; never add them.
Incomplete and unclassified energy never acquire an eligible reference ratio.
Known-energy coverage is not complete time coverage. Gappy results are explicitly
limited to recorded portions, with concrete reasons beside the verdict.
Flow context remains independent evidence and never an extra efficiency correction.
Reference differences do not prove savings or causal improvements.
See the [English design and formula](WEATHER-NORMALIZED-COMPARISON.md).

Deutsch: Unter **Diagnose → Effizienzanalyse → Außentemperaturvergleich** den
zweiten Zeitraum aktivieren, Datumsbereiche prüfen und **Vergleich laden** wählen.
Je Seite sind bis zu 90 abgeschlossene Berliner Kalendertage möglich. Beide
Seiten teilen einschließlich Wartezeit ein Berechnungsbudget von 120 Sekunden.
Bei mehreren Messkonfigurationen je Seite eine auswählen. Klassenwerte bleiben
gemessene Beobachtungen; unterschiedliche Quellen, kleine Stichproben, fehlende
Energiedaten und lückenhafter Vorlaufkontext werden ausdrücklich genannt. Unter
den vollständigen Zeitraumdetails bleiben alle Quellen, Tage, Teilenergien und
Messwertverläufe einsehbar. Eine höhere Arbeitszahl ist kein Einsparungsnachweis.

## API, attribution and remaining work

`GET /api/v1/diagnostics/cycles` accepts `from`, `to` and optional
`minimumRunMinutes`, with a maximum window of 7 days. Its rule is
**compressor-short-runs**, method **4**. `GET /api/v1/diagnostics/efficiency`
accepts `from` and `to`, with a maximum window of 90 days (plus one hour for DST) and whole-second
boundaries. Both require ISO-8601 timestamps with a timezone and use existing history authentication, readiness,
validation and cancellation handling. `GET /api/v1/diagnostics/dhw` accepts
`from` and `to` for at most 31 days with whole-second boundaries, uses the same
authentication/readiness/cancellation handling and returns method
**dhw-charges-v1**. None of these endpoints sends device commands.

Under **Über**, HeishaMon acknowledgements precede Wärmewacht acknowledgements.
The diagnostic methods adapt selected parts of
[Wärmewacht v0.23.3](https://github.com/waermewacht/integration/tree/v0.23.3), with
explicit Cockpit extensions for derived modes, outage exclusion and defrost-start
assessment. See [third-party notices](../THIRD-PARTY-NOTICES.md) and the bundled
[MIT notice](../third-party/Waermewacht-LICENSE.txt).
[Original project](https://github.com/waermewacht/integration) ·
[Interactive demo](https://waermewacht.github.io/integration/?lang=de).

The two-period comparison with recorded flow actual/target context is implemented.
Weather-normalized comparisons and release qualification remain future work in the
[product proposal](WAERMEWACHT-RELEASE-SPEC.md). Annual windows up to 366 days are
explicitly deferred to 2027, as documented below. This document does not announce a
new release or change the current installed version.

### Complete 90-day source accounting / Vollständige 90-Tage-Bilanz

Period efficiency (`waermewacht-energy-v4`) and outdoor profiles
(`outdoor-efficiency-v2`, including A/B) use the same read-only provenance resolver.
It reproduces the retained historical Shelly import's last-frame-per-30-second-slot
selection (Time descending, Id descending), SHA256-derived epoch identifier,
marker receipt timestamp and both migrated power channels with the original
120-second raw quality rule. The historical import contract is C → heat pump
(old Heater column), A → internal heater (old Heatpump column), watts, scale 1.
Only exact matches share a stable hashed device/channel profile. Similar powers,
large generation numbers, missing raw evidence or different devices do not prove
compatibility. Current MQTT generation 1 stays separate. Original Samples and
original generation identifiers remain unchanged.

`provenance` describes the resolution method, channel roles and original sessions
with observed date ranges. The preserved ShellySamples table is the durable proof;
it is not a cache and is not modified. Without that proof observations keep their
original separate identities. Do not remove the raw evidence without first
persisting an equivalent versioned provenance record. The provenance resolver
preserves the original sample schema and dependencies. Current 90-day request
bounds and the separate disposable diagnostic cache are described below.

The proven missing-frame sentinel is not a meter or a session. It contributes no
source AZ, no fallback electricity and no invented zero. Its valid paired thermal
components remain in global incomplete energy and daily `unassignedIncomplete`,
separate from attributed sources. Regular original left-pair boundaries, defrost,
standby, zero heat, weather classes and flow weighting remain unchanged. A source
change at the right boundary does not discard the recorded left interval. Unique
heating dates are counted once even across many sessions of a verified profile.

Cross-configuration energy and duration totals are check sums. Period mode and
combined AZ are withheld (`mixedSources`) if more than one configuration has
contributing energy intervals. Individual verified source ratios remain available.
No daily or session ratios are averaged. Empty configurations do not block later
valid energy or alone suppress its AZ. Source cards and the single-profile chart
page through 64 identities; pagination never changes totals. A/B matches stable
semantic identities, not local display numbers.

These diagnostic requests use a common 120-second budget and consistent deferred SQLite read
snapshot for provenance, energy and A/B flow context. Source results have an
explicit 4096-configuration safety budget and provenance loading at most 100,000
slots per bounded provenance read (loaded in five-day sections). Exceeding a resource budget fails rather than silently
excluding any later energy. Ninety-day windows are supported;
366-day windows remain future work; revision-aware diagnostic day caching is described below.

Deutsch: Historische Shelly-Neustartsitzungen werden nur bei exakt belegter
Geräte- und Kanalherkunft als ein Messpfad ausgewertet. Aktuelle oder ungeprüfte
Konfigurationen bleiben getrennt. Sitzungen, Herkunft und technische Kennungen
stehen in Details. Quellenübergreifende Energiesummen sind Kontrollsummen, keine
gemeinsame Arbeitszahl. Fehlende Stromwerte bleiben unbekannt; vorhandene
Teilwärme bleibt separat sichtbar. Die Quellenwahl beziehungsweise Anzeigeseite
ändert weder Energien noch Laufzeiten. Vollständig verarbeitet bedeutet nicht
lückenlos gemessen.

### Direct period source ratios / Quellen-AZ direkt in der Zeitraumbilanz

The period balance shows **Arbeitszahlen je Messkonfiguration** directly below
the overall energy cards. Each configuration has its recorded range and visible
heating/DHW ratios, status and valid-pair duration. Energy components and provenance
remain expandable details; browsing source pages never changes totals. For mixed
configurations a visible explanation states that the same measured consumers are
not verified for all configurations, so a combined ratio could mislead. The overall
energies remain check totals. Missing ratios still distinguish no data from the
minimum 0.5-kWh/positive-heat rule. No accounting or API behavior changes.

Deutsch: Die einzelnen Arbeitszahlen stehen unmittelbar unter der Zeitraumbilanz,
ohne einen Quellenbereich aufklappen zu müssen. Bei unterschiedlichen Messkonfigurationen
steht dort auch der Grund für die fehlende gemeinsame AZ. Energiekomponenten und
Herkunft lassen sich je Konfiguration aufklappen; Berechnung und Summen bleiben gleich.

### Diagnostic day cache / Diagnose-Tagescache

The period balance, outdoor profile and A/B comparison now use a separate,
rebuildable diagnostic cache. Outdoor requests accept 1–90 completed Berlin calendar days per profile; the period balance accepts up to 90 days plus one DST hour.
`DiagnosticDays` stores unrounded additive states per Berlin day and semantic
source/profile, including original sessions, complete/incomplete energy, mode
and defrost durations, exclusions, known-component counts, UTC weather-hour
sums and exact flow-temperature×seconds sums. Period state retains cooling
standby and known auxiliary components even when other auxiliary intervals are
unknown. Ratios, means, thresholds and statuses are calculated after merging;
daily ratios or rounded averages are never averaged. Original source and power
pair rules remain distinct for period and outdoor integration. In particular,
context-only timestamps must not create period energy pairs.

The measurement database holds a durable random dataset identity, random
per-timestamp revision tokens and the disposable cache in three separate SQL
tables. SQLite triggers track INSERT/UPDATE/DELETE of relevant sample and
preserved Shelly rows, old and new timestamps, sampling periods and metadata.
Deletion tombstones are retained through the context boundary. Stamps include
the method/provenance version, schema, recorded sampling plan, earliest source
marker, actual historical mode seed and original lookback/lookahead revisions.
A changed value with unchanged count/latest timestamp therefore invalidates its
cache. Whole-file imports atomically replace identity, revisions and cache with
the imported measurements; older source databases receive empty cache tables
on migration. Missing or altered tracking triggers cause raw fallback, never
unchecked cache reuse. Bad payload hashes/JSON are rebuilt from measurements.

Only complete settled days with recorded lookahead are persisted. Partial UTC
boundary days and unsettled days are calculated from original neighbours. Cold
work is bounded to chunks of five days inside a common 120-second
read deadline, cancellation and reader slot. Both A/B profiles see one deferred
SQLite snapshot. Cache writes occur only afterwards through a separate short
transaction; if the recorder owns the writer slot, persistence is skipped and
the complete calculation is still returned. Each payload is limited to 2 MiB;
oversized states remain raw rather than losing energy. Warm reads also verify
inputs in a shared snapshot. The response's technical `cache` metadata counts
hit days, newly calculated cacheable days and uncached fragments. A technically
incomplete request fails rather than asserting complete processing.

The raw defrost-origin seed now matches the stream's known phases: valid valve,
recorded valid compressor value and no valid defrost-on flag. Valve values
inside a long compressor outage cannot change the later defrost origin merely
because a window/day/chunk boundary moved. This correction is shared by raw and
cached calculation and covered by an outside-context historical edit test.

Cache clearing deletes only `DiagnosticDays`; it never deletes the preserved
Shelly provenance evidence or dataset identity. Retention removes expired day
entries before obsolete revision tombstones. A monotonic persisted retention
fence is checked on cache lookup and persistence, so in-flight older readers
cannot restore usable expired entries after pruning. Retained days do not need
a global cache reset. Raw measurements, known gaps and
quality judgments are not repaired or extrapolated by cache construction. The
calendar `DailyEnergy` cache remains independent. No dependencies or product
version changed. 366-day windows remain a future stage;
timing on Docker does not establish Pi performance.

Deutsch: Der Diagnose-Tagescache speichert Rohsummen je abgeschlossenem Berliner
Tag und Messkonfiguration. Arbeitszahlen und Vorlaufmittel entstehen erst beim
Zusammenführen. Sommerzeit, unbekannte Energie, Quellenwechsel und Abtauung
behalten ihre bisherigen Regeln. Korrekturen, Löschungen, Samplingänderungen und
Pi-Importe werden über Herkunft und Datenrevisionen erkannt; gewöhnliche neue
Messungen in späteren Tagen verändern alte Tagesrevisionen nicht. Unvollständige
Randtage bleiben Rohdatenrechnung. Der Cache ist löschbar und wiederaufbaubar,
seine Löschung entfernt keine Rohdaten oder Herkunftsnachweise. Die aktuelle
Grenze liegt bei 90 Tagen: abgeschlossene Berliner Kalendertage für das
Temperaturprofil und je A/B-Seite, bis zu 90 Tage plus eine Stunde
Zeitumstellungstoleranz für die UTC-Zeitraumbilanz. Das gemeinsame
Berechnungsbudget beträgt 120 Sekunden einschließlich Wartezeit.
Vollständig verarbeitet bedeutet weiterhin nicht lückenlos gemessen.


### 90-day analysis, progress and cancellation / 90-Tage-Auswertung, Fortschritt und Abbruch

The period balance, outdoor profile and both A/B windows support 90 days.
Their optional `/stream` GET variants use authenticated, request-owned NDJSON:
`progress` frames contain completed/total Berlin day fragments and a stage;
exactly one `result` frame ends a successful calculation. Error frames contain
sanitized codes, never database details. The original JSON endpoints remain
available. Completed work counts processed sections, not valid measurement
coverage. Partial edge days and periods without readings remain visible.

The UI shows preparation, cache validation, processed sections and finalization.
Progress is emitted after validated cache reuse or completed cold chunks; raw
fallback advances at observed day boundaries. A bounded latest-update channel
runs concurrently with calculation, including synchronous SQLite operations.
The progress bar remains indeterminate during preparation and finalization.
Only the final result is displayed. The Cancel button aborts the same fetch and
passes request cancellation through reader waits, SQL and chunk loops. Navigating
away or applying another range also cancels old work. Retry starts a new request.
Server work is awaited during cleanup, with a 120-second calculation deadline
and a 125-second overall stream deadline. No background job or device command
is created. Cancelled calculations do not persist pending cache states.

Across multi-day gaps, one original successor timestamp distinguishes a broken
energy pair from the dataset's final unpaired sample. It is included in cache
validity; day-state format version 2 rebuilds older entries. Source provenance
is read in bounded five-day sections even on the uncached reference path.
Sources and energies remain separate, missing energy is never filled in, and
AZ/flow means are computed only from merged unrounded sums.

Deutsch: Zeitraumbilanz, Außentemperaturprofil und beide A/B-Zeiträume sind bis
90 Tage auswählbar. Das Temperaturprofil verwendet abgeschlossene Berliner
Kalendertage; die UTC-Zeitraumbilanz erlaubt zusätzlich eine Stunde für die
Zeitumstellung. Fortschritt bedeutet verarbeitete Tagesabschnitte, ausdrücklich
keine Aussage zur Messdatenabdeckung. Vorbereitung, Prüfung gespeicherter Tage,
Verarbeitung und Ergebnisaufbereitung werden getrennt angezeigt. „Berechnung
abbrechen“ beendet auch die laufende Serverberechnung; es erscheint kein
Teilergebnis. „Neu laden“ startet erneut. Bereichswechsel und das Verlassen der
Ansicht brechen alte Anfragen ebenfalls ab. Die Berechnung bleibt auf 120 Sekunden
begrenzt. Messkonfigurationen bleiben getrennt, Datenlücken und unbekannte
Energie bleiben sichtbar. Jahreszeiträume mit 366 Tagen sind noch nicht umgesetzt.

### Deferred to 2027 / Bewusst auf 2027 zurückgestellt

Decision dated 2026-12-09: defer the annual analysis with up to 366 days,
including its resource concept and implementation, to 2027. It is not the next
implementation step. Reconsider it when a longer measurement history is
available; no automatic start or fixed implementation date is scheduled.

Entscheidung vom 09.12.2026: Die Jahresauswertung mit bis zu 366 Tagen wird
einschließlich Ressourcenkonzept und Umsetzung bewusst auf 2027 zurückgestellt.
Sie ist nicht der nächste Umsetzungsschritt. Mit einer längeren Messhistorie
soll sie erneut betrachtet werden; ein automatischer Start oder fester
Umsetzungstermin ist nicht vorgesehen.
