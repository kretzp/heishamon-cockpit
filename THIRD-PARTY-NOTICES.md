# Third-party notices

## Wärmewacht cycling and energy accounting

The diagnostic period-energy accounting adapts the method and formulas of
[Wärmewacht v0.23.3](https://github.com/waermewacht/integration/tree/v0.23.3),
commit `8f8b38b58ed1c275b9f01aac61f1be0d6cd35b8c`:
`custom_components/waermewacht/energy.py` (`mode_ratio`, `combined_ratio`,
`ratio`), `runtime.py` (`_book`, `_running`), `runs.py` (`RunTracker.mode`),
`profiles_heishamon.py`, `runs.py` (`RunTracker`), `cycling.py` (`cycle_stats`,
`max_starts_per_hour`) and the 0.5-kWh minimum in `const.py`.
The DHW charge diary also adapts the charge-boundary/defrost handling,
maximum-minus-start temperature lift and 0.2-kWh charge minimum from
`charges.py` (`Charge`, `ChargeTracker`, `charge_ratio`). Unlike delayed
Home Assistant counters, Cockpit integrates timestamped power directly, closes
known idle charges and uses the observed sterilization flag rather than a
temperature-only inference. The implementation and comparison cases are in
`DhwCharges.cs`, `HistoryDhwCharges.cs`, `DhwChargeTests.cs` and
`DhwDiaryHistoryTests.cs`.
The independent C# implementation is in `PeriodEfficiency.cs`,
`HistoryDiagnosticEfficiency.cs`, `CycleAnalysis.cs`, `CompressorRunTracker.cs`
and `HistoryCycles.cs`;
the cycling activity classification follows `profiles_heishamon.py`.
Comparison cases are in `CycleAnalysisTests.cs`, `CycleHistoryTests.cs`,
`WaermewachtCyclingTests.cs`, `DefrostCyclingTests.cs`,
`PeriodEfficiencyTests.cs` and `DiagnosticEfficiencyTests.cs`.
Cockpit-specific phase inference, long-outage exclusion and defrost-start warning
exclusion extend the pinned upstream method; see [diagnostics](documentation/DIAGNOSTICS.md).
It integrates recorded power samples rather than Home Assistant counters,
keeps gaps explicit and never invents missing auxiliary or defrost heat.
The Cockpit-specific Anlagencheck groups these existing methods with recorded
data-quality and auxiliary-heater signal observations. Its additional heater
checks adapt mild-weather (5 °C, 2 kWh, three heating days) and normal-DHW
(ten charges, >10% share) thresholds from upstream `health.py`, hourly weather
aggregation from `curve.py`, and charge-share accounting from `charges.py`.
`HeaterEnergy.cs`, `MildHeaterCheck.cs` and `DhwHeaterCheck.cs` implement these
with Cockpit-specific original power pairs, measured weather duration, internal
heater signal partitions and stricter complete-charge evidence. Their focused
comparison tests are in `HeaterCheckTests.cs` and `HeaterChecksHistoryTests.cs`.
The outdoor profile additionally adapts local daily-mean weather grouping and
2-K classes from `curve.py`. `OutdoorEfficiency.cs` uses original timestamped
power pairs and existing heating/defrost accounting, actual weather duration,
fixed unmerged classes, separate sources and explicit incomplete-energy
partitions. It displays measured class ratios below seven days with a small-
sample limitation rather than adopting the upstream hard day-count gate.
Zero-heat heating input remains in its class denominator. Focused cases are in
`OutdoorEfficiencyTests.cs` and `OutdoorEfficiencyHistoryTests.cs`.
Copyright (c) 2026 Wärmewacht contributors. The full MIT notice is preserved in
[`third-party/Waermewacht-LICENSE.txt`](third-party/Waermewacht-LICENSE.txt)
and included by the existing package and Docker notice collection.

HeishaMon Cockpit includes third-party software. Those components retain their respective copyrights, license terms and notices; the project's MPL-2.0 notice does not replace them.

Optional Windows service installation downloads [WinSW v2.12.0](https://github.com/winsw/winsw/releases/tag/v2.12.0) (MIT). Its original license is supplied as `WinSW-LICENSE.txt` with the Windows package and copied into the installation. The x64 executable is downloaded only after service opt-in and verified against the SHA256 pinned in `installation/install-service.ps1`.

Supplied license texts, notices, package metadata and source references are collected in `third-party/`. `third-party/inventory.json` identifies the package versions and hashes of collected files. The collection includes development dependencies for source-build transparency; listing a package does not mean it is linked into every application artifact. `third-party/REVIEW.md` identifies packages that still require explicit notice review.

The shadcn components retain their MIT notice, preserved both alongside their source and in the collection. npm package metadata and NuGet nuspec files preserve authorship, declared license and upstream project references. Some packages omit a standalone license text; metadata alone must not be treated as the missing permission notice.

Regenerate the collection with `node tools/collect-third-party.mjs` after installing locked npm dependencies and restoring the required NuGet target runtimes. Use `NUGET_PACKAGES` if the cache is outside `.cache/nuget/packages`. Review the collection against the exact source snapshot and shipped artifacts before public distribution. The package builder includes this document and the collection in the installed application directory.

The owner has accepted the reviewed dependency licenses and origins. This records no replacement license for third-party material. Missing original notices must not be filled with invented copyright holders or dates.
