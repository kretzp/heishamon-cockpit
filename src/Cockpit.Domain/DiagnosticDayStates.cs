namespace Cockpit.Domain;

// Additive, unrounded states. Ratios, means, thresholds and quality statuses are
// derived only after merging. These are deliberately separate from DailyEnergy.
public sealed record DiagnosticCacheUsage(int HitDays, int BuiltDays, int UncachedFragments);
public sealed record FlowTotalsState(long Active, long Unknown, long Actual, long Target, long Paired, long Derived,
    double ActualSum, double TargetSum, double PairedActual, double PairedTarget);
public sealed record PeriodModeState(string Mode, double Running, double Thermal, double Standby, double Auxiliary,
    double Defrost, long UnknownAuxiliary, long Seconds, long Observed, long Derived);
public sealed record PeriodSourceState(string Source, string Generation, long From, long To,
    IReadOnlyList<PeriodModeState> Modes, EfficiencyProvenance? Provenance);
public sealed record DiagnosticPeriodState(long From, long To, IReadOnlyDictionary<string, long> Observed,
    IReadOnlyDictionary<string, long> Excluded, IReadOnlyList<PeriodSourceState> Sources);
public sealed record OutdoorTotalsState(double Heat, double Input, double Aux, double Standby, double Defrost,
    int HeatPairs, int InputParts, int AuxPairs, int StandbyPairs, int DefrostParts, int Intervals,
    long Seconds, long Derived, long DefrostSeconds, FlowTotalsState Flow);
public sealed record WeatherHourState(long Hour, double Sum, long Seconds);
public sealed record OutdoorGroupState(string Source, string Generation, long From, long To,
    EfficiencyProvenance? Provenance, long Observed, OutdoorTotalsState Weather,
    OutdoorTotalsState NoWeather, OutdoorTotalsState Incomplete);
public sealed record DiagnosticOutdoorState(OutdoorDayWindow Window, IReadOnlyList<WeatherHourState> Hours,
    IReadOnlyList<OutdoorGroupState> Groups, IReadOnlyDictionary<string, long> Excluded,
    long Recorded, long Unknown, long Outage, long Heating, int TemperatureIntervals,
    OutdoorTotalsState UnassignedIncomplete, double StandbyKwh, bool StandbyKnown);
public sealed record DiagnosticDayState(DiagnosticPeriodState Period, DiagnosticOutdoorState Outdoor);

public sealed partial class PeriodEfficiencyAnalysis
{
    private bool restoredStates;
    public DiagnosticPeriodState ExportState()
    {
        Finish();
        return new(from, to, new Dictionary<string, long>(observed), new Dictionary<string, long>(excluded),
            sources.Select(s => new PeriodSourceState(s.Key.Source, s.Key.Generation, s.Value.From, s.Value.To,
                s.Value.Modes.Select(m => new PeriodModeState(m.Key, m.Value.ElectricalWattSeconds, m.Value.ThermalWattSeconds,
                    m.Value.StandbyWattSeconds, m.Value.AuxiliaryWattSeconds, m.Value.DefrostWattSeconds,
                    m.Value.UnmeasuredAuxiliarySeconds, m.Value.Seconds, m.Value.Observed, m.Value.DerivedModeSeconds)).ToArray(), s.Value.Ledger.Result())).ToArray());
    }
    public void MergeState(DiagnosticPeriodState state)
    {
        if (previous is not null || state.From < from || state.To > to || state.To <= state.From || state.From != (cursor ?? from))
            throw new InvalidOperationException("Invalid or overlapping diagnostic day.");
        restoredStates = true;
        foreach (var (key, value) in state.Observed) observed[key] += value;
        foreach (var (key, value) in state.Excluded) excluded[key] = excluded.GetValueOrDefault(key) + value;
        foreach (var s in state.Sources) {
            if (!sources.TryGetValue((s.Source, s.Generation), out var target)) {
                if (sources.Count >= EfficiencySourceLedger.MaximumSources) throw new EfficiencyResourceLimitException();
                sources.Add((s.Source, s.Generation), target = new(s.From));
            }
            target.From = Math.Min(target.From, s.From); target.To = Math.Max(target.To, s.To); target.Ledger.Merge(s.Provenance);
            foreach (var m in s.Modes) {
                var t = target.Modes[m.Mode];
                t.ElectricalWattSeconds += m.Running; t.ThermalWattSeconds += m.Thermal;
                t.StandbyWattSeconds += m.Standby; t.AuxiliaryWattSeconds += m.Auxiliary; t.DefrostWattSeconds += m.Defrost;
                t.UnmeasuredAuxiliarySeconds += m.UnknownAuxiliary; t.Seconds += m.Seconds; t.Observed += m.Observed; t.DerivedModeSeconds += m.Derived;
            }
        }
        cursor = state.To;
    }
}

public sealed partial class OutdoorEfficiencyAnalysis
{
    private bool restored;
    private readonly HashSet<long> restoredDays = [];
    private static OutdoorTotalsState ExportTotals(Totals t) => new(t.Heat, t.Input, t.Aux, t.Standby, t.Defrost,
        t.HeatPairs, t.InputParts, t.AuxPairs, t.StandbyPairs, t.DefrostParts, t.Intervals,
        t.Seconds, t.Derived, t.DefrostSeconds, t.Flow.Export());
    private static void RestoreTotals(Totals t, OutdoorTotalsState s)
    {
        t.Heat += s.Heat; t.Input += s.Input; t.Aux += s.Aux; t.Standby += s.Standby; t.Defrost += s.Defrost;
        t.HeatPairs += s.HeatPairs; t.InputParts += s.InputParts; t.AuxPairs += s.AuxPairs; t.StandbyPairs += s.StandbyPairs;
        t.DefrostParts += s.DefrostParts; t.Intervals += s.Intervals; t.Seconds += s.Seconds; t.Derived += s.Derived;
        t.DefrostSeconds += s.DefrostSeconds; t.Flow.Restore(s.Flow);
    }
    public DiagnosticOutdoorState ExportDay()
    {
        if (days.Length != 1) throw new InvalidOperationException("Export requires exactly one day.");
        Finish();
        var d = days[0]; var catalog = sources.Values.ToDictionary(s => s.Id);
        return new(d.Window, d.Hours.Select(h => new WeatherHourState(h.Key, h.Value.Sum, h.Value.Seconds)).ToArray(),
            d.Groups.Select(g => { var s = catalog[g.Key]; return new OutdoorGroupState(s.Name, s.Generation, s.From, s.To,
                s.Ledger.Result(), g.Value.Observed, ExportTotals(g.Value.Weather), ExportTotals(g.Value.NoWeather), ExportTotals(g.Value.Incomplete)); }).ToArray(),
            d.Excluded.Where(e => e.Key != "insufficientWeatherDay").ToDictionary(e => e.Key, e => e.Value), d.Recorded, d.Unknown, d.Outage, d.Heating, d.TemperatureIntervals,
            ExportTotals(d.UnassignedIncomplete), standby, standbyKnown);
    }
    public void MergeDay(DiagnosticOutdoorState state)
    {
        if (previous is not null || !restoredDays.Add(state.Window.From)) throw new InvalidOperationException("Overlapping diagnostic day.");
        var day = days.Single(d => d.Window == state.Window);
        restored = true;
        foreach (var h in state.Hours) day.Hours.Add(h.Hour, (h.Sum, h.Seconds));
        foreach (var g in state.Groups) {
            if (!sources.TryGetValue((g.Source, g.Generation), out var source)) {
                if (sources.Count >= EfficiencySourceLedger.MaximumSources) throw new EfficiencyResourceLimitException();
                source = new("source-" + (sources.Count + 1), g.Source, g.Generation, g.From); sources.Add((g.Source, g.Generation), source);
            }
            source.From = Math.Min(source.From, g.From); source.To = Math.Max(source.To, g.To); source.Ledger.Merge(g.Provenance);
            var target = new Group { Observed = g.Observed };
            RestoreTotals(target.Weather, g.Weather); RestoreTotals(target.NoWeather, g.NoWeather); RestoreTotals(target.Incomplete, g.Incomplete);
            day.Groups.Add(source.Id, target);
        }
        foreach (var e in state.Excluded) day.Excluded.Add(e.Key, e.Value);
        day.Recorded = state.Recorded; day.Unknown = state.Unknown; day.Outage = state.Outage; day.Heating = state.Heating;
        day.TemperatureIntervals = state.TemperatureIntervals; RestoreTotals(day.UnassignedIncomplete, state.UnassignedIncomplete);
        standby += state.StandbyKwh; standbyKnown |= state.StandbyKnown;
    }
}
