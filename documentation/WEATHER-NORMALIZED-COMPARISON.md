# Weather-normalized A/B comparison

Status: released in 1.3.0 as part of Diagnostics (beta), 11 December 2026.
This document records the design and its explicit accounting boundaries.
All future concept documents are written in English.

## Purpose

Compare two periods of up to 90 completed Berlin calendar days each. Show
measured heating performance factors alongside a **temperature-standardized
heating performance factor for each proven common electricity source**.
Both periods receive the same reference heat distribution across shared
outdoor-temperature bins, reducing the effect of different temperature mixes.

This is a temperature standardization, not a complete weather correction,
annual SPF, certified SCOP or proof of savings. Wind, solar gain, humidity,
room temperature, building changes and operating conditions remain possible
influences. DHW and cooling retain their separate existing balances. Annual
analysis beyond 90 days remains deferred until 2027.

## Recorded inputs and accounting boundary

- Reuse daily outdoor-temperature means and fixed 2 degree Celsius bins.
  A weather day still requires at least 20 hours of valid temperature data.
  Today and future days are excluded. Berlin calendar boundaries preserve
  actual 23-hour and 25-hour DST days.
- Reuse historical operating-mode assignments, including inferred sections.
  Integrate only original complete heat/electricity pairs. Never fill missing
  heat or electricity, and never extend a measured interval over an outage.
- Preserve the existing outdoor heating balance: assigned heating-origin
  defrost and measured auxiliary electricity are included. Separately reported
  standby electricity is excluded from this particular heating ratio.
- Match sources only by proven semantic identity `(ElectricalSource,
  Generation)`, not local display numbers or similar power values. Existing
  proven historical source consolidation remains in place.
- Each source receives an independent result. Never form a combined ratio
  across electricity sources or unproven configurations. A one-sided source
  remains visible without a standardized comparison; other common sources
  can still be compared independently.

## Symmetric reference calculation

For each source, determine the sufficiently supported common bin set K.
For period s and bin k, Q is the unrounded measured heat and E the unrounded
measured electricity. The class performance factor is Q/E.

```text
heatShare_A,k = Q_A,k / sum(Q_A over K)
heatShare_B,k = Q_B,k / sum(Q_B over K)
weight_k      = (heatShare_A,k + heatShare_B,k) / 2

referenceElectricity_s = 100 * sum(weight_k * E_s,k / Q_s,k)
standardizedPF_s       = 100 / referenceElectricity_s
```

Both periods contribute equally even when their lengths differ. Swapping A
and B preserves weights and exchanges results. Performance factors must not
be averaged arithmetically: factors 2 and 4 for equal heat shares give 2.67.

The 100 kWh of reference heat is a labelled comparison basis, not measured
or imputed energy. Original heat/electricity totals remain unchanged. The
percentage electricity difference is `(reference_B/reference_A - 1)*100`,
with A explicitly identified as the denominator. It is not actual saved kWh.

Do not interpolate, extrapolate, fit a heating-load curve or average daily
performance factors. Existing heating-day counts can include partial source
days and do not establish full-day source exposure. Consequently kWh/day
reweighting would be misleading with the current measurements.

## Eligibility and coverage

These are product heuristics, not normative thresholds or confidence intervals:

1. Each common bin needs at least seven heating days on each side, positive
   heat and an eligible complete-pair ratio with at least 0.5 kWh electricity.
   A heating day may be partial; recorded duration is shown separately.
2. At least two such common bins are required for an overall standardization.
   An individual bin remains directly comparable without claiming weather
   normalization.
3. Eligible common bins must contain at least 80% of both complete classified
   heat and complete classified electricity for this source on each side.
   Otherwise retain the class comparison and suppress the overall reference.
4. Coverage denominators include complete classified pairs with electricity
   but zero heat. Such a bin additionally blocks the overall standardization;
   bad operation must not disappear merely because its ratio is undefined.
   Known components of incomplete pairs remain separate excluded energy and
   enter neither the reference nor these denominators.
5. Show energy without qualified weather, incomplete-pair energy, their known
   durations, inferred mode time and period-wide unknown/outage time separately.
   Unknown kWh cannot be counted or treated as zero. Energy coverage only
   describes known energy and does not prove complete time coverage.

A result with measurement gaps applies only to recorded portions, with an
explicit limitation. Unknown-state and outage durations can overlap and are
never added into one supposed total missing duration. A source support failure
limits that source, not another independently supported source.

## Flow temperatures and interpretation

Flow actual/target remain explanatory context in the shared bins, not another
mathematical efficiency correction. Their paired means use simultaneous valid
values during active regular heating, excluding defrost. The existing minimum
one-hour paired duration, 80% paired coverage and no unknown activity still
apply to the displayed scope. Do not mix bins into a supposedly standardized
flow mean. Missing flow limits interpretation, not an otherwise eligible
energy reference. A changed target may be the intervention under investigation
and is an explicit observation rather than an automatic exclusion.

Retain notices for overlapping/identical windows and different lengths.
Shared days are not independent observations. A lower reference electricity
value alone is not evidence that an intervention caused an improvement.

## Presentation

The existing A/B view includes a temperature-standardized section. Each source
shows its verdict first, followed by its limitation and concrete reason:
for example, 'B needs less reference electricity (recorded portions only)'
or 'No overall standardized comparison available (insufficient shared bins)'.

Show measured heating factors and actual heat/electricity totals separately
from reference factors and electricity per 100 kWh reference heat. Display
common heat and electricity as numerator/denominator and percentage for A/B,
excluded class energy/duration, unclassified energy, incomplete known energy,
and inferred time. Class details contain counts, duration, energy, ratio,
reference weights, eligibility reasons and flow context. Existing measured
class observations retain daily weather mean/minimum/maximum and flow differences.

Explain the reference at the result: both periods use the same heat distribution
across shared outdoor bins; missing measurements are never filled. State the
heating/defrost/auxiliary/standby accounting boundary and remaining influences.
Comparison notices are neutral blue with text and symbols. Technical identifiers
and method versions remain collapsed under Technical Details. Source cards use
the existing 64-source pagination; it never truncates the calculation. Mobile
layouts stack values without mandatory horizontal scrolling.

## Implementation and verification contract

The calculation is a pure domain operation over existing unrounded daily and
source/bin aggregates. It never changes raw measurements, recording or cache
payloads. Raw and cached profiles use the same comparison calculation.
The existing shared 120-second deadline, cancellation, progress and consistent
A/B database snapshot remain in force. There is no cross-source ratio and no
zero substituted for an unavailable factor.

Tests cover harmonic weighting, different weather mixes, A/B reversal,
unequal volumes, day/energy thresholds, the 80% boundary, zero-heat electricity,
source identities, missing/incomplete energy and independent flow evidence.
SQLite integration compares raw/cold/warm results, including the eligible path.
Existing DST and 90-day progress/cancellation tests remain applicable.
Validate actual 90-day measurements against raw calculations and independently
recompute source eligibility, weights and ratios. Real data may legitimately
produce no overall standardized value; do not lower gates to manufacture one.
Browser verification covers source separation, eligible and blocked results,
readable limitations and narrow mobile layouts.

## Basis and scope of the method

The UK [heat-pump field-trial analysis](https://assets.publishing.service.gov.uk/media/5a7f09a0e5274a2e87db3727/analysis_data_second_phase_est_heat_pump_field_trials.pdf)
describes energy-ratio accounting and the importance of source temperature,
flow temperature and system boundaries. The symmetric reference and eligibility
thresholds here are Cockpit-specific choices, not a certified SCOP procedure.
