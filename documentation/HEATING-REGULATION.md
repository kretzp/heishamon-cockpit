# Heating regulation: Comfort and Efficiency

Version 1.1.0 adds HeishaMon's heating regulation setting throughout Cockpit.
German labels are **Komfort** and **Effizienz**; all six interface languages are
supported. This setting is separate from **Heating curve / Direct target**.

## Operation

- In **Control**, the heating regulation status sits next to quiet mode. In the
  operator form, select **Heating control** after **Quiet mode**, then choose
  **Comfort** or **Efficiency**. The current value and an explanation are shown.
- **Efficiency** starts with reduced compressor output to save energy.
  **Comfort** increases output faster to reach the target flow temperature,
  subject to the heat pump's own limits. Neither mode guarantees a particular
  recovery time or removes protection limits or defrost cycles.
- Click **Review change**, inspect the old and requested values, and explicitly
  confirm before sending. Selection alone does not send a command. The command
  log records the send attempt and subsequent matching observation. A matching
  value is not proof that a particular command caused the device state.
- The existing writer/admin permissions, control opt-in, freshness checks,
  connection checks, error guard, command coordination and cooldown apply.
  Retained, stale, invalid or missing readings block the command. Commands are
  not automatically repeated or replayed after reconnect or restart. This
  feature does not enable control or change the heat pump automatically.

## Displays and history

**Overview** shows the current mode alongside the other operating states and
provides a measurement-chart button. Existing saved order preferences are kept;
the new state is initially inserted after quiet mode.

**System model → Hydraulics & energy flow** shows both heating regulation and
quiet mode above the diagram. Each has a chart button. Stale or retained values
are marked as stale; missing or invalid values are unknown. These statuses do
not change the model's current activity or drive its animations.

**History → Observed operating states** contains an independent heating regulation
chart after quiet mode, using the same time-range and zoom controls. The
measurement dialog uses observed intervals. Missing, stale, invalid or mixed
buckets remain gaps rather than becoming Comfort or Efficiency. Recording starts
when valid readings arrive; older periods are not backfilled. Existing samples
remain intact and no database schema migration is required.

## HeishaMon and MQTT

Replace `panasonic_heat_pump` with the installation's configured topic base.

| Purpose | Topic | Value |
| --- | --- | --- |
| Read heating regulation | `panasonic_heat_pump/main/Heating_Control` (TOP139) | `0` Comfort, `1` Efficiency |
| Set heating regulation | `panasonic_heat_pump/commands/SetHeatingControl` (SET39) | `0` Comfort, `1` Efficiency |
| Read curve/direct selection, a different setting | `panasonic_heat_pump/main/Heating_Mode` (TOP76) | `0` heating curve, `1` direct target |

Cockpit names the new metric `heatingRegulation` and its command
`setHeatingRegulation`. The existing `heatingControlMode` metric still represents
TOP76. MQTT commands use QoS 0 and retain=false.

TOP139 belongs to the HeishaMon **Installer settings** topic group. In firmware
with configurable topic groups, enable that group's publishing in HeishaMon and
save its settings manually. A value visible through HeishaMon's individual HTTP
topic query does not establish that MQTT publishing is enabled. Wait for a fresh
MQTT publication; a broker's retained value alone is insufficient. Cockpit
explains this prerequisite but does not change HeishaMon configuration.

Existing MQTT writer permissions must cover the command topic. The bounded
legacy live-test mode remains limited to its original DHW command and does not
enable this control. The C# MCP server supports `setHeatingRegulation`: `0` Comfort
and `1` Efficiency. Use `get_command_context`, `prepare_command` and, only after
explicit human approval of the displayed old/new values, `confirm_command`.
The client requires `cockpit.control`, a writer/admin account and enabled MCP
write access. Extended-control opt-in and all ordinary safety checks still apply.

## Verification and limits

The simulator verifies both directions with explicit confirmation, command-ID
specific readback and recorded history. Unit and isolated MQTT tests cover enum
validation, policy restrictions, freshness, conflict detection, non-retained
publishing and no replay. Desktop/mobile tests cover the displays, all interface
languages, missing/stale states and saved overview preferences.

TOP139 reading and fresh MQTT reception have been observed on a Panasonic
WH-SDC0509L3E5 / WH-WDG05LE5 with HeishaMon 4.4.0. Actual acceptance of
`SetHeatingControl` by that real heat pump has **not** been tested. No device
setting was changed during implementation, deployment or availability checks.
Simulator and packaging checks do not establish real-device write compatibility.

Release 1.1.0 was checked with locked solution restore, a Release build, 289 unit
tests and 183 integration tests, plus self-contained publishes for `win-x64`,
`linux-x64` and `linux-arm64` using their respective lockfiles. Frontend build,
chart, theme, language and translated release-note checks passed. The full
desktop/mobile simulator run passed 292 tests and skipped four; its 14 failures
were resolved by updating the expected status counts and fixing narrow-screen
text reflow. All affected cases passed focused reruns, including all six
languages at 320 pixels with enlarged text spacing. A network-isolated Docker
simulator smoke test covered frontend delivery, read-only mode, non-root execution
and persistence. Packaging success does not prove execution on each target device.

Sources: [HeishaMon MQTT topics](https://github.com/heishamon/HeishaMon/blob/main/MQTT-Topics.md),
[HeishaMon topic definitions](https://github.com/heishamon/HeishaMon/blob/main/HeishaMon/decode.h),
and Panasonic service manual PAPAMY2307068CE, page 119, section 25, Heating control.
