# Quiet mode priority

Version 1.2.0 adds quiet mode priority to Control, Overview, the system model and
state history. It is separate from the quiet-mode level and from Comfort/Efficiency
heating regulation.

| Value | English label | HeishaMon reading |
| --- | --- | --- |
| 0 | Noise | TOP141 `main/Quiet_Mode_Priority` |
| 1 | Capacity | TOP141 `main/Quiet_Mode_Priority` |

This describes a priority choice, not measured electrical power. Missing, stale or
retained readings do not become valid operating states. HeishaMon must publish
current installer-group topics; Cockpit does not enable that group automatically.

## View and change

The Overview status card is inserted after Quiet mode in existing saved layouts.
The system-model status and Overview card open the corresponding measurement chart.
History places the state timeline after Quiet mode and before Heating regulation.
Existing history is preserved without backfilling older values.

Under Control, read context, choose Noise or Capacity and prepare the change.
Review old/new values and explicitly confirm. Normal writer/admin roles,
extended-control permissions, current non-retained readings, revision checks,
command journals and readback checks apply. The MQTT command is
`SetQuietModePriority`; no retained command is sent.

The legacy bounded live-test mode does not enable this control. The C# MCP server
retains its eight-command allowlist and does not expose `setQuietModePriority` in
1.2.0. Use the supported control UI or HTTP command API with ordinary authorization
and confirmation.

Labels, explanations and chart states support all six UI languages. Existing tests
cover simulator, MQTT mapping, history and UI behavior. Acceptance of writes on a
real heat pump remains unverified.
