# Overview cards

Choose **Overview → Arrange tiles** to show the visibility checkboxes for the
upper readings, system measurements and the six lower operating-state cards. Select or clear a checkbox to show or
hide a card. Drag visible cards or use their keyboard controls to change order.
Visibility and ordering are saved in the current browser, not shared between
devices. Existing order preferences are preserved when enabling new cards.
Hiding a card does not disable its MQTT subscription or history recording.

The following temperature cards are available from version 1.0.5 and start hidden:

| Card | HeishaMon identifier | Topic below the configured MQTT prefix |
| --- | --- | --- |
| Outdoor unit pipe temperature | TOP21 | `main/Outside_Pipe_Temp` |
| Evaporator outlet temperature | TOP53 | `main/Eva_Outlet_Temp` |
| Compressor discharge temperature | TOP50 | `main/Discharge_Temp` |

These are read-only measurements in degrees Celsius, displayed with two decimal places in cards, chart tooltips and axes. Opening a temperature
card uses the existing measurement chart, time ranges and CSV export. Enable a
hidden card before opening its chart. Only values received and recorded after collection
started are available; adding a measurement does not backfill earlier history.
Missing or invalid values remain unavailable, and historical charts preserve
quality gaps instead of inventing readings. Simulator mode supplies sample values
for the additional measurements without connecting to a heat pump.

## Actual and target temperatures

From 1.2.0, a separate Quiet mode priority card and state timeline accompany Quiet
mode. See [quiet mode priority](QUIET-MODE-PRIORITY.md) for values, topic requirements
and confirmed control.

The **Flow / Target** and **Hot water / Target** cards show both readings. The
flow target uses TOP7 (`main/Main_Target_Temp`); there is no separate flow-target
card. Clicking either combined card opens actual and target curves with a shared
legend and time range. Actual values use a solid line and targets a dashed line
in a different color. CSV export and the original-value table include both
measurements. Missing or invalid targets remain gaps; they are not replaced by
actual readings. The German headings are **Vorlauf / Soll** and **Warmwasser / Soll**.

The **Spread / Target** card combines the measured flow/return spread with the
existing heating delta TOP23 (`main/Heat_Delta`) in kelvins, with two decimal
places. Its chart, table and CSV contain both readings. Its German heading is
**Spreizung / Soll**. The indoor card is labelled **Indoor / Target** (**Innen / Soll**)
and retains its separately configured room and target temperature sources.

In Arrange tiles, the **Visible operating states** group sits directly above the
lower heat pump, heater, curve/direct selection, quiet mode, Comfort/Efficiency
heating regulation and error-status cards.
Each has its own visibility checkbox; the choice persists after reloading.

From 1.1.0, **Heating control** shows Comfort or Efficiency using TOP139
`main/Heating_Control`. It is separate from TOP76's heating curve/direct target
selection. Existing saved layouts initially insert the new state after quiet
mode. Its chart button opens the recorded state intervals; unavailable readings
remain unknown and stale readings retain their quality marker. See
[heating regulation](HEATING-REGULATION.md) for MQTT setup and switching.

## Customize overview and history charts

Version 1.2.0 introduces these shared chart appearance controls.

Expand **Customize chart** (**Diagramm anpassen**) below a chart in Overview or
History to change its appearance. Numeric history and COP charts support lines,
bars or points, area fill, stepped lines and measurement symbols. Chart height,
SVG or Canvas rendering and advanced ECharts options are available in the same
section. Height choices depend on the chart; the daily consumption calendar
retains its larger calendar heights. Operating-state timelines and the calendar
keep their specialized representation, so line-specific controls are disabled.

Appearance settings are saved per chart in the current browser. The compact
Overview temperature chart and the corresponding History chart share these
settings. Other chart groups and individual operating-state timelines retain
their own settings. The charts opened from measurement cards use the same editor
and keep their existing measurement-specific settings. Colours remain available
per measurement in **Colours** (**Farben**), shared with measurement-card charts;
calculated trends and paired analysis overlays keep their distinct styling.

Advanced options must be a JSON object of at most 100,000 characters. Choose
**Apply options** to apply the JSON over the chart's themed defaults. Invalid JSON
shows an error without replacing the applied options. If an accepted option
combination cannot be rendered, the chart reports the problem; correct the
options or choose **Reset settings** to restore the chart's default appearance.
Resetting a chart does not reset the separate trend toggle or the history's
per-measurement colour choices. Unavailable browser storage is reported and
changes remain usable in the current view.

Appearance settings do not modify recorded measurements, quality gaps, tables
or CSV exports. Advanced JSON can override displayed data, so the original-value
tables and CSV remain the reference for recorded readings.
