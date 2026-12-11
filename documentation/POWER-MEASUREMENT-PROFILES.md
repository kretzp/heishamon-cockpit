# Confirmed meter configurations

An acquisition generation is a local settings counter, not a physical meter ID.
Separate installations can record the same meter with different counters.
Cockpit keeps those counters and all recorded samples unchanged.

The history database's `ConfirmedPowerProfiles` table holds explicit operator
confirmation of equivalent meters and channel mappings. This evidence belongs
to that dataset; it is not inferred from equal powers, topics or counter values.
Each binding specifies a generation, an inclusive UTC-second `FromTime`, an
exclusive `ToTime`, a shared `ProfileId` and confirmed `Channels`, including units
and scaling. Only complete recorded slots within a binding are assigned.
Use distinct profile IDs for different physical meters or channel configurations.
Overlapping bindings or inconsistent channels for one profile are rejected.
No public API creates these confirmations. Apply reviewed, parameterized SQL
while the recorder is stopped; do not rewrite `Samples` or their generations.
An empty table retains the previous conservative separation.

For a verified historical Shelly profile, `Generation` may instead contain
`profile:<legacy-profile-id>`. This binding is applied only after the original
per-slot device, epoch, timestamps and channels have passed raw-frame verification.
Unmatched frames and other devices remain separate even inside the same time
range. Conflicting generation and profile bindings fail the calculation.

Confirmed sessions share one AZ calculated from unrounded energy sums, retaining
the original session identifiers and time ranges in the source details. Gaps,
quality checks, minimum electrical energy and other exclusions remain unchanged.
Period, outdoor and A/B diagnostics use the same binding evidence. The complete
binding list participates in the cache identity: adding, changing or removing
evidence invalidates old results without rewriting recorded energy.

On 11 December 2026 the operator confirmed that the Pi history and Docker
recording use the same electricity meter and channel mapping. Their modern
sessions 1 and 2 can therefore be bound within their verified time ranges.
The operator subsequently also confirmed the older Shelly import as the same
meter. Its verified legacy profile is bound to the same configuration over the
closed historical import range. Original legacy session identifiers are retained;
unverified frames and unrelated generations are not declared equivalent.
