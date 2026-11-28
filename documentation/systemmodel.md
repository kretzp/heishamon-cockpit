# System model

**System model** is the first tab and the default view. The existing Overview remains available immediately after it.

The diagram uses the same telemetry snapshot and SignalR connection as the other views. It does not open an additional MQTT connection or send device setpoints. Outdoor and indoor housings are selected automatically from the detected Aquarea model. Known IDs and signatures are matched exactly; unknown models receive a neutral drawing without an assumed pump location.

## Configuration per installation

Administrators select **Configure model**. Options include one or two heating circuits, underfloor heating or radiators for each circuit, a hot-water tank, an inline buffer tank, pipe temperatures and animation settings. Changes appear as a preview before saving. **Cancel** restores the saved view.

**Save** stores the configuration centrally under `PlantModel` in the existing `<History:Path>.settings.json` file. It applies to all users and browsers of that installation and survives restarts. Other open System model views reload the configuration at least every 30 seconds. A save conflict prompts the user to reload; changes made by someone else are not overwritten automatically.

Only signed-in administrators can save changes. Readers and operators see the shared configuration without editing controls. The API enforces the same role restriction, existing CSRF protection and revision checks. Anonymous simulator installations without authentication provide a read-only view.

## Measurements and animation

From 1.1.0, a status strip above **Hydraulics & energy flow** shows the
Comfort/Efficiency heating regulation and quiet mode, each with a chart button.
On narrow screens the statuses wrap onto separate rows. Stale and retained
values are marked as stale; missing or invalid states are unknown. These
read-only displays do not change settings or drive animations. Switching is
available in Control through its confirmation flow. See
[heating regulation](HEATING-REGULATION.md) for the TOP139 publishing prerequisite
and the distinction from heating curve/direct target selection.

Flow temperature, return temperature, temperature difference and water pressure are displayed with exactly two decimal places throughout the System model view, including the diagram, component inspector and measurement explorer. Number formatting follows the selected interface language.

Pump rotation and water-flow animation both follow valid pump-speed readings (`pumpSpeed`, rpm). A positive pump speed enables both animations, and their tempo increases proportionally with pump speed and the configured animation-speed multiplier. At 2,000 rpm and the default multiplier, water-flow animation takes 1.45 seconds per cycle and pump rotation takes 1.2 seconds. Water flow remains a displayed measurement and does not determine circulation or animation tempo. Fan animation follows fan speed, and refrigerant animation follows compressor frequency. Current activity is derived from compressor operation, valve position, defrost state and the selected operating mode. Selecting a mode alone does not indicate active heating. With the compressor at 0 Hz, positive pump speed means **Circulation**, and 0 rpm means **Standby**. Missing, invalid, stale, retained or negative pump-speed readings leave this activity **Unknown** and stop both hydraulic animations; water flow is never used as a fallback. A valid `heatpumpState` of 0 indicates **Off**, taking priority over circulation, standby, heating, cooling and hot water. Defrosting retains highest priority. Pump and water-flow animation can still show pump run-on while the activity is Off. Pump circulation and fan run-on may remain visible independently of the compressor.

Invalid, unknown, stale, historical or retained readings, and readings that are no longer current after a connection loss, are not displayed as current measurements and do not drive animation. COP comes from the existing validated backend calculation. Electrical and thermal power are shown for the operating mode that is actually active. Missing measurements are not simulated.

The measurement explorer lists received snapshot fields, including optional and external sensors, data quality and time since receipt. The component inspector groups available readings by component. Missing zone-2 or refrigerant-circuit sensors are not invented.

Component selectors sit directly below the animated diagram. On desktop screens, their readings appear to the right of the diagram; on narrow screens, they appear below it. Fans and pump rotors rotate around fixed axes in their own local coordinates. Positioning and rotation are separate so that rotors remain inside their housings during animation and live updates.

The desktop diagram scales proportionally to a height of 370–480 pixels, while the system-status panel receives at least 320 pixels of width. Larger labels and measurement text improve readability. The component selectors remain directly underneath. Below the desktop breakpoint of 1,100 pixels, the complete diagram scales proportionally to the available width without horizontal scrolling. Desktop diagram sizing remains unchanged. Diagram labels also scale down on narrow screens; full measurement values remain available in the component inspector and measurement explorer.

## Diagram limitations

Outdoor housings and indoor modules share a common scale. Pipes and internal component positions remain schematic. H/J/K systems use refrigerant lines between the outdoor and indoor units; L/M systems use hydraulic connections. The Aquarea primary-pump marker sits inside the indoor module, or in the outdoor unit for monobloc and standalone M-series models.

Where two fans are drawn, both currently use the available Fan-1 speed reading. Heating circuit 2 and an inline buffer tank are optional diagram components; enabling them does not imply that additional sensors or a particular mixing-valve configuration are available. The tank shown in the diagram may also represent an integrated All-in-One tank. The diagram does not replace an installation drawing or hydraulic design.

The verified housing families and manufacturer sources are documented in the [design concept](../prototypes/aquarea-hydraulik/KONZEPT.md). The automated frontend test checks known model mappings against the backend catalogue.

## Automated verification

The catalogue test checks all 91 legacy IDs, the additional confirmed L-series signature and the common equipment scale. The browser matrix checks twelve representative devices from all ten housing families, including older and current All-in-One modules and the tall M-series tank. It runs on desktop and mobile and checks housing selection, fan count, pump location, fixed rotation axes, optional heating circuits and the absence of horizontal page overflow.

The operating-state matrix covers heating, hot water, cooling, defrosting, off, circulation, standby and connection loss. Regression tests also cover contradictory pump-speed and water-flow readings and unavailable pump-speed data. Additional tests cover stale and historical readings, unknown models, administrator permissions, CSRF, persistence across restarts and revision conflicts. These checks use simulated measurements; they do not establish operation on a real heat pump.

## House temperature from MQTT

Under **Settings → Temperature data**, administrators can enable **Use MQTT house temperature**
and enter an exact MQTT topic and payload path, using the existing configured broker.
The payload must contain a numeric temperature in °C (−50 to 100). Leave the path
empty for a direct number, or use the same limited JSON paths as alternative power
readings, for example `$.temperature` or `$.sensors[0].temperature`. MQTT wildcards
are not accepted. Saving applies the subscription without restarting the application.

When enabled, the house drawing, the **Indoor** overview tile and its measurement
chart, and the **Indoor** series in temperature history and its CSV export use this
source instead of the indoor unit's room temperature. Missing or invalid readings
display a dash (`-` in the diagram, `—` in the tile). Historical charts retain their
existing quality gaps. Retained and stale temperatures remain
visible, including the last MQTT temperature after a disconnect. There is no
fallback to the indoor unit while enabled. Disable the checkbox and save to restore
the indoor unit reading. Existing installations default to disabled. The original
indoor telemetry and heat-pump control are unaffected.

A separate **House target temperature via MQTT** group in the same settings tab
has its own checkbox, exact topic and payload path. It can use the same topic as
the actual temperature with a different JSON path. When enabled, it supplies
**Indoor target** on the overview tile. When disabled, the tile continues to use
the heat pump's indoor target. Missing or invalid enabled MQTT readings do not
fall back to the heat pump; stale and retained readings remain visible.
The house diagram displays the MQTT target in smaller text below the actual
room temperature only when the option is enabled and a usable reading exists.
Saving updates the subscription immediately. This display source does not send
setpoints to the heat pump or change the control-page target.

The pipe temperature display also shows the flow target (**Vorlauf-Soll (Anlage)**)
from HeishaMon TOP7 (`main/Main_Target_Temp`) below the actual flow temperature.
It uses the reported setpoint rather than calculating one from the heating curve.
Missing targets display `-`; stale target temperatures remain visible.

## Daily history completeness

In **Settings → Installation & data storage**, **Tagesverlauf unvollständig ab**
sets the minimum valid daily coverage in hours (default **20 h**, range **1–24 h**).
A completed day below this coverage is incomplete; a day at or above it is complete.
The setting applies immediately to historical calendar colors, status labels and CSV
exports, without changing recorded measurements or calculated consumption. Current
and future days retain their separate status. A fully covered 23-hour daylight-saving
day is complete even with a 24-hour threshold.

## Sterilisation status

Fresh, valid active sterilisation telemetry (TOP69) displays **Sterilisation** in
both the system model status and the application operating-status header, including
electric heating phases with the compressor stopped. Defrost and Off retain priority.
During this mode, the sterilisation target (TOP70) appears after the normal hot-water
target in the diagram and overview. Stale or retained status messages do not announce
an active cycle. An active status does not confirm that a cycle completed successfully.
