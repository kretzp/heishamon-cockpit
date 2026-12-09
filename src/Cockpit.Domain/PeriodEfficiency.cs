namespace Cockpit.Domain;

public sealed record EfficiencyObservation(long Time, long ExpectedNext, string Phase, int? State,
    string? ElectricalSource, string? Generation, double? ElectricalWatts, double? ThermalWatts,
    double ValidUntil, string? ExclusionReason)
{
    public EfficiencyProfile? Profile { get; init; }
    public bool MissingSourceFrame { get; init; }
    public string? SourceIdentity => Profile?.Id ?? Generation;
    public bool Running { get; init; } = true;
    public bool IsDefrost { get; init; }
    public bool DerivedMode { get; init; }
    public double? AuxiliaryWatts { get; init; } = 0;
}
public sealed record EfficiencyModeResult(string Mode, double? ElectricalKwh, double? ThermalKwh,
    double? PerformanceFactor, long ValidSeconds, long ObservedSeconds, string Status)
{
    public double? RunningElectricalKwh { get; init; }
    public double? StandbyElectricalKwh { get; init; }
    public double? AuxiliaryElectricalKwh { get; init; }
    public double? DefrostElectricalKwh { get; init; }
    public long UnmeasuredAuxiliarySeconds { get; init; }
    public bool MultipleSources { get; init; }
    public long DerivedModeSeconds { get; init; }
}
public sealed record EfficiencySourceResult(string ElectricalSource, string Generation, long From, long To,
    IReadOnlyList<EfficiencyModeResult> Modes)
{
    public EfficiencyProvenance? Provenance { get; init; }
}
public sealed record EfficiencyExclusion(string Reason, long Seconds);
public sealed record PeriodEfficiencyResult(long From, long To, long ExpectedSeconds, long ValidSeconds,
    IReadOnlyList<EfficiencyModeResult> Modes, IReadOnlyList<EfficiencySourceResult> Sources,
    IReadOnlyList<EfficiencyExclusion> Exclusions)
{
    public bool AnalysisComplete => true;
    public string MethodVersion => "waermewacht-energy-v4";
    public DiagnosticCacheUsage? Cache { get; init; }
    public double MinimumElectricalKwh { get; init; }
    public EfficiencyModeResult? Combined { get; init; }
}

// Integrate left-endpoint watts only between compatible, observed neighbours.
// No point COP or daily ratio is averaged to obtain a period performance factor.
public sealed partial class PeriodEfficiencyAnalysis(long from, long to, double minimumElectricalKwh = 0.5)
{
    private readonly Dictionary<(string Source, string Generation), SourceTotals> sources = new();
    private readonly Dictionary<string, long> excluded = new();
    private readonly Dictionary<string, long> observed = new() { ["heat"] = 0, ["dhw"] = 0, ["cooling"] = 0 };
    private EfficiencyObservation? previous;
    private long? cursor;

    private sealed class ModeTotals
    {
        public double ElectricalWattSeconds, ThermalWattSeconds;
        public double StandbyWattSeconds, AuxiliaryWattSeconds, DefrostWattSeconds;
        public long UnmeasuredAuxiliarySeconds;
        public long Seconds, Observed, DerivedModeSeconds;
    }
    private sealed class SourceTotals(long start)
    {
        public long From = start, To = start;
        public readonly EfficiencySourceLedger Ledger = new();
        public readonly Dictionary<string, ModeTotals> Modes = new() { ["heat"] = new(), ["dhw"] = new(), ["cooling"] = new() };
    }

    public void Observe(EfficiencyObservation current)
    {
        if (previous is { } last) Integrate(last, current);
        else Exclude("dataGap", from, current.Time);
        previous = current;
    }

    private void Integrate(EfficiencyObservation a, EfficiencyObservation b)
    {
        var start = Math.Max(from, a.Time);
        var end = Math.Min(to, b.Time);
        if (end <= start) return;
        cursor = end;
        var seconds = end - start;
        if (b.Time != a.ExpectedNext) { Exclude("dataGap", start, end); return; }
        if (a.ExclusionReason == "restart" || b.ExclusionReason == "restart") { Exclude("restart", start, end); return; }
        // Left Riemann sum: changes at b belong to the next interval. Known
        // mode/source transitions do not discard the preceding recorded energy.
        if (a.Phase is not ("heat" or "dhw" or "cooling") || a.Phase == "cooling" && a.Running)
        { Exclude(a.Phase, start, end); return; }
        observed[a.Phase] += seconds;
        if (a.ElectricalSource is null || a.Generation is null)
        { Exclude("invalidSource", start, end); return; }
        if (a.MissingSourceFrame) { Exclude("invalidPower", start, end); return; }
        var key = (a.ElectricalSource, a.SourceIdentity!);
        if (!sources.TryGetValue(key, out var group))
        {
            if (sources.Count >= EfficiencySourceLedger.MaximumSources) throw new EfficiencyResourceLimitException();
            sources[key] = group = new(start);
        }
        group.To = end;
        group.Ledger.Observe(a, start, end);
        var mode = group.Modes[a.Phase];
        mode.Observed += seconds;
        // Unknown activity at the right boundary does not invalidate the preceding
        // known left interval; its recorded powers/source still must be valid.
        var reason = RecordedEnergyPair.DataExclusion(a, b);
        if (reason is not null) { Exclude(reason, start, end); return; }
        var electricity = a.ElectricalWatts!.Value * seconds;
        var thermal = a.ThermalWatts!.Value * seconds;
        if (!double.IsFinite(mode.ElectricalWattSeconds + electricity) || !double.IsFinite(mode.ThermalWattSeconds + thermal))
        { Exclude("invalidPower", start, end); return; }
        if (a.Running || a.ThermalWatts > 0) mode.ElectricalWattSeconds += electricity;
        else mode.StandbyWattSeconds += electricity;
        if (a.AuxiliaryWatts is { } aux && double.IsFinite(aux) && aux >= 0) mode.AuxiliaryWattSeconds += aux * seconds;
        else mode.UnmeasuredAuxiliarySeconds += seconds;
        if (a.IsDefrost) mode.DefrostWattSeconds += electricity + (a.AuxiliaryWatts ?? 0) * seconds;
        mode.ThermalWattSeconds += thermal;
        mode.Seconds += seconds;
        if (a.DerivedMode) mode.DerivedModeSeconds += seconds;
    }

    public PeriodEfficiencyResult Finish() => Finish(to);

    public PeriodEfficiencyResult Finish(long end)
    {
        var until = Math.Clamp(end, from, to);
        if (restoredStates && cursor != until) throw new InvalidOperationException("Incomplete diagnostic day aggregation.");
        Exclude("dataGap", cursor ?? from, until);
        var uncertain = excluded.Any(pair => pair.Value > 0 && pair.Key is not ("standby" or "cooling" or "defrost" or "heater"));
        var groups = sources.Select(pair => new EfficiencySourceResult(pair.Key.Source, pair.Key.Generation,
            pair.Value.From, pair.Value.To, pair.Value.Modes.Where(m => m.Key != "cooling").Select(m => Result(m.Key, m.Value, m.Value.Observed, false)).ToArray()) { Provenance = pair.Value.Ledger.Result() }).ToArray();
        var modes = observed.Where(pair => pair.Key != "cooling").Select(pair => {
            var measured = sources.Values.Select(g => g.Modes[pair.Key]).Where(m => m.Seconds > 0).ToArray();
            var sum = Sum(measured);
            return Result(pair.Key, sum, pair.Value, measured.Length > 1, uncertain);
        }).ToArray();
        var all = Sum(sources.Values.SelectMany(g => g.Modes.Where(m => m.Key != "cooling").Select(m => m.Value)));
        var cooling = Sum(sources.Values.Select(g => g.Modes["cooling"]));
        all.StandbyWattSeconds += cooling.StandbyWattSeconds;
        all.Seconds += cooling.Seconds;
        all.DerivedModeSeconds += cooling.DerivedModeSeconds;
        return new(from, until, until - from, all.Seconds, modes, groups,
            excluded.Where(pair => pair.Value > 0).Select(pair => new EfficiencyExclusion(pair.Key, pair.Value)).ToArray()) {
                MinimumElectricalKwh = minimumElectricalKwh,
                Combined = Result("combined", all, observed.Values.Sum(), sources.Values.Count(g => g.Modes.Values.Any(m => m.Seconds > 0)) > 1, uncertain, true)
            };
    }

    private static ModeTotals Sum(IEnumerable<ModeTotals> values)
    {
        var items = values.ToArray();
        return new() { Seconds = items.Sum(m => m.Seconds), DerivedModeSeconds = items.Sum(m => m.DerivedModeSeconds), ElectricalWattSeconds = items.Sum(m => m.ElectricalWattSeconds),
            ThermalWattSeconds = items.Sum(m => m.ThermalWattSeconds), StandbyWattSeconds = items.Sum(m => m.StandbyWattSeconds),
            AuxiliaryWattSeconds = items.Sum(m => m.AuxiliaryWattSeconds), DefrostWattSeconds = items.Sum(m => m.DefrostWattSeconds),
            UnmeasuredAuxiliarySeconds = items.Sum(m => m.UnmeasuredAuxiliarySeconds) };
    }

    private EfficiencyModeResult Result(string mode, ModeTotals totals, long expected, bool mixed, bool uncertain = false, bool withStandby = false)
    {
        var valid = totals.Seconds > 0;
        var electric = totals.ElectricalWattSeconds + totals.AuxiliaryWattSeconds + (withStandby ? totals.StandbyWattSeconds : 0);
        var ratio = !mixed && valid && totals.ThermalWattSeconds > 0 && electric > 0 && electric / 3600000 >= minimumElectricalKwh
            ? totals.ThermalWattSeconds / electric : (double?)null;
        return new(mode, valid ? electric / 3600000 : null,
            valid ? totals.ThermalWattSeconds / 3600000 : null, ratio.HasValue && double.IsFinite(ratio.Value) ? ratio : null,
            totals.Seconds, expected, !valid ? "noData" : mixed ? "mixedSources" : ratio is null ? "insufficientEnergy"
                : uncertain || totals.Seconds < expected || totals.UnmeasuredAuxiliarySeconds > 0 ? "partial" : "available") {
                RunningElectricalKwh = valid ? totals.ElectricalWattSeconds / 3600000 : null,
                StandbyElectricalKwh = valid ? totals.StandbyWattSeconds / 3600000 : null,
                AuxiliaryElectricalKwh = valid && totals.UnmeasuredAuxiliarySeconds == 0 ? totals.AuxiliaryWattSeconds / 3600000 : null,
                DefrostElectricalKwh = valid ? totals.DefrostWattSeconds / 3600000 : null,
                UnmeasuredAuxiliarySeconds = totals.UnmeasuredAuxiliarySeconds, MultipleSources = mixed, DerivedModeSeconds = totals.DerivedModeSeconds
            };
    }

    private void Exclude(string reason, long start, long end)
    {
        start = Math.Max(from, start); end = Math.Min(to, end);
        if (end <= start) return;
        excluded[reason] = excluded.GetValueOrDefault(reason) + end - start;
        cursor = end;
    }
}
