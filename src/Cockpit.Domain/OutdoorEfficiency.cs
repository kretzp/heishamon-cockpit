namespace Cockpit.Domain;

public sealed record OutdoorDayWindow(string Date, long From, long To);
public sealed record OutdoorEnergy(double? ThermalKwh, double? ElectricalKwh, double? AuxiliaryKwh,
    double? StandbyKwh, double? DefrostKwh, long Seconds, long DerivedSeconds, long DefrostSeconds, int Intervals)
{
    public bool Complete { get; init; } = true;
    public bool RatioAllowed { get; init; } = true;
    public double? PerformanceFactor => Complete && RatioAllowed && ThermalKwh > 0 && ElectricalKwh > 0 && ElectricalKwh + 1e-9 >= 0.5
        ? ThermalKwh / ElectricalKwh : null;
}
public sealed record OutdoorSource(string Id, string ElectricalSource, string Generation, long From, long To)
{
    public EfficiencyProvenance? Provenance { get; init; }
}
public sealed record OutdoorSourceDay(string SourceId, long ObservedHeatingSeconds, OutdoorEnergy Classed,
    OutdoorEnergy Unclassified, OutdoorEnergy Incomplete)
{
    public OutdoorFlowContext? Flow { get; init; }
}
public sealed record OutdoorDay(string Date, long From, long To, double? MeanTemperatureC,
    long TemperatureSeconds, int TemperatureIntervals, bool QualifiedWeather, long ObservedHeatingSeconds,
    long UnknownStateSeconds, long SystemOutageSeconds, IReadOnlyList<OutdoorSourceDay> Sources,
    IReadOnlyList<EfficiencyExclusion> Exclusions)
{
    public OutdoorEnergy? UnassignedIncomplete { get; init; }
}
public sealed record OutdoorBin(string SourceId, double LowerC, double UpperC, int HeatingDays,
    long ObservedHeatingSeconds, OutdoorEnergy Energy, IReadOnlyList<string> Dates)
{
    public bool SmallSample => HeatingDays < 7;
    public OutdoorFlowContext? Flow { get; init; }
}
public sealed record OutdoorEfficiencyResult(long From, long To, long ExpectedSeconds,
    long TemperatureSeconds, long ObservedHeatingSeconds, long UnknownStateSeconds, long SystemOutageSeconds,
    double? StandbyKwh, OutdoorEnergy Classed, OutdoorEnergy Unclassified, OutdoorEnergy Incomplete, IReadOnlyList<OutdoorSource> Sources, IReadOnlyList<OutdoorBin> Bins,
    IReadOnlyList<OutdoorDay> Days)
{
    public bool AnalysisComplete => true;
    public string MethodVersion => "outdoor-efficiency-v2";
    public DiagnosticCacheUsage? Cache { get; init; }
    public string TimeZone => "Europe/Berlin";
    public double BinWidthC => 2;
    public int MinimumWeatherSeconds => 72000;
    public double MinimumElectricalKwh => 0.5;
    public int ReferenceDays => 7;
    public long SourceLimitSeconds => Days.Sum(day => day.Exclusions.Where(e => e.Reason == "sourceLimit").Sum(e => e.Seconds));
}

// Daily mean chooses a fixed class. Only jointly observed, complete heating
// energy enters that class; known incomplete components remain separate.
public sealed partial class OutdoorEfficiencyAnalysis(IReadOnlyList<OutdoorDayWindow> windows, IReadOnlyList<FlowContextSegment>? context = null)
{
    private sealed class Totals
    {
        public double Heat, Input, Aux, Standby, Defrost;
        public int HeatPairs, InputParts, AuxPairs, StandbyPairs, DefrostParts, Intervals;
        public long Seconds, Derived, DefrostSeconds;
        public readonly OutdoorFlowTotals Flow = new();
        public void Add(EfficiencyObservation a, EfficiencyObservation b, long seconds)
        {
            var factor = seconds / 3600000d;
            var electricKnown = RecordedEnergyPair.Power(a.ElectricalWatts) && RecordedEnergyPair.Power(b.ElectricalWatts);
            var thermalKnown = RecordedEnergyPair.Power(a.ThermalWatts) && RecordedEnergyPair.Power(b.ThermalWatts);
            var auxKnown = RecordedEnergyPair.Power(a.AuxiliaryWatts) && (b.AuxiliaryWatts is null || RecordedEnergyPair.Power(b.AuxiliaryWatts));
            Seconds += seconds; Intervals++;
            if (a.DerivedMode) Derived += seconds;
            if (a.IsDefrost) DefrostSeconds += seconds;
            if (thermalKnown) { Heat += a.ThermalWatts!.Value * factor; HeatPairs++; }
            if (electricKnown)
            {
                var value = a.ElectricalWatts!.Value * factor;
                if (a.Running || a.ThermalWatts > 0) { Input += value; InputParts++; }
                else { Standby += value; StandbyPairs++; }
                if (a.IsDefrost && (a.Running || a.ThermalWatts > 0)) { Defrost += value; DefrostParts++; }
            }
            if (auxKnown)
            {
                var value = a.AuxiliaryWatts!.Value * factor;
                Aux += value; AuxPairs++; Input += value; InputParts++;
                if (a.IsDefrost) { Defrost += value; DefrostParts++; }
            }
        }
        public void Merge(Totals other)
        {
            Flow.Merge(other.Flow);
            Heat += other.Heat; Input += other.Input; Aux += other.Aux; Standby += other.Standby; Defrost += other.Defrost;
            HeatPairs += other.HeatPairs; InputParts += other.InputParts; AuxPairs += other.AuxPairs;
            StandbyPairs += other.StandbyPairs; DefrostParts += other.DefrostParts; Intervals += other.Intervals;
            Seconds += other.Seconds; Derived += other.Derived; DefrostSeconds += other.DefrostSeconds;
        }
        public OutdoorEnergy Result() => new(HeatPairs > 0 ? Heat : null, InputParts > 0 ? Input : null,
            AuxPairs > 0 ? Aux : null, StandbyPairs > 0 ? Standby : null, DefrostParts > 0 ? Defrost : null,
            Seconds, Derived, DefrostSeconds, Intervals);
    }
    private sealed class Group
    {
        public long Observed;
        public readonly Totals Weather = new(), NoWeather = new(), Incomplete = new();
    }
    private sealed class Day(OutdoorDayWindow window)
    {
        public readonly OutdoorDayWindow Window = window;
        public readonly Totals UnassignedIncomplete = new();
        public readonly Dictionary<long, (double Sum, long Seconds)> Hours = [];
        public readonly Dictionary<string, Group> Groups = [];
        public readonly Dictionary<string, long> Excluded = [];
        public long Recorded, Unknown, Outage, Heating;
        public int TemperatureIntervals;
        public void Exclude(string reason, long seconds) => Excluded[reason] = Excluded.GetValueOrDefault(reason) + seconds;
    }
    private sealed class Source(string id, string source, string generation, long from)
    {
        public readonly string Id = id, Name = source, Generation = generation;
        public long From = from;
        public long To = from;
        public readonly EfficiencySourceLedger Ledger = new();
    }
    private readonly Day[] days = windows.Select(w => new Day(w)).ToArray();
    private readonly Dictionary<(string, string), Source> sources = [];
    private DiagnosticFrame? previous;
    private OutdoorEfficiencyResult? result;
    private double standby;
    private bool standbyKnown;
    private long? unresolvedStart;
    private long unresolvedEnd;
    private bool normalizedOutage;
    private long From => windows[0].From;
    private long To => windows[^1].To;
    public static double ClassLower(double temperature) => Math.Floor(temperature / 2) * 2 + 0d;
    private static bool Weather(double? value) => value is >= -35 and <= 45;

    public void Observe(DiagnosticFrame row)
    {
        if (result is not null) return;
        if (previous is { } before)
        {
            var until = Math.Min(row.Energy.Time, before.Energy.ExpectedNext);
            Metadata(before, until);
            Energy(before, row, until);
            Gap(before.Energy.ExpectedNext, row.Energy.Time);
        }
        else Gap(From, row.Energy.Time);
        previous = row;
    }
    private void Pieces(long start, long end, Action<Day, long, long> action)
    {
        if (end <= From || start >= To || end <= start) return;
        foreach (var day in days)
        {
            var a = Math.Max(start, day.Window.From); var b = Math.Min(end, day.Window.To);
            if (b > a) action(day, a, b);
        }
    }
    private static bool Unresolved(DiagnosticFrame row) => row.CompressorRunning is null || row.Energy.DerivedMode
        || row.Phase is "unknown" or "gap" or "outage";
    private void FlushUnknown()
    {
        if (unresolvedStart is { } start && (normalizedOutage || unresolvedEnd - start > CompressorRunTracker.GapToleranceSeconds))
            Pieces(start, unresolvedEnd, (d, a, b) => d.Outage += b - a);
        unresolvedStart = null; normalizedOutage = false;
    }
    private void TrackUnknown(long start, long end, bool unknown, bool normalized = false)
    {
        if (end <= start) return;
        if (!unknown) { FlushUnknown(); return; }
        if (unresolvedStart.HasValue && start > unresolvedEnd) FlushUnknown();
        unresolvedStart ??= start; unresolvedEnd = Math.Max(end, unresolvedStart.Value);
        normalizedOutage |= normalized;
    }
    private void Gap(long start, long end) => TrackUnknown(start, end, true);
    private void Metadata(DiagnosticFrame row, long until)
    {
        TrackUnknown(row.Energy.Time, until, Unresolved(row), row.Phase == "outage");
        Pieces(row.Energy.Time, until, (day, start, end) => {
            var seconds = end - start;
            day.Recorded += seconds;
            if (Unresolved(row) || row.ReportedDefrost is null) day.Unknown += seconds;
            if (row.Energy.Phase == "heat") day.Heating += seconds;
            if (!Weather(row.OutsideTemperatureC)) return;
            day.TemperatureIntervals++;
            while (start < end)
            {
                var hour = start / 3600; var next = Math.Min(end, (hour + 1) * 3600);
                var old = day.Hours.GetValueOrDefault(hour);
                day.Hours[hour] = (old.Sum + row.OutsideTemperatureC!.Value * (next - start), old.Seconds + next - start);
                start = next;
            }
        });
    }
    private Source? Identity(EfficiencyObservation a, long at, long end)
    {
        if (a.ElectricalSource is null || a.Generation is null) return null;
        var key = (a.ElectricalSource, a.SourceIdentity!);
        if (!sources.TryGetValue(key, out var source))
        {
            if (sources.Count >= EfficiencySourceLedger.MaximumSources) throw new EfficiencyResourceLimitException();
            source = new("source-" + (sources.Count + 1), key.Item1, key.Item2, at);
            sources.Add(key, source);
        }
        source.To = Math.Max(source.To, end);
        source.Ledger.Observe(a, at, end);
        return source;
    }
    private void Energy(DiagnosticFrame frame, DiagnosticFrame right, long until, string? forcedReason = null)
    {
        var a = frame.Energy; var b = right.Energy;
        var adjacent = b.Time == a.ExpectedNext;
        var restart = a.ExclusionReason == "restart" || b.ExclusionReason == "restart";
        var dataReason = RecordedEnergyPair.DataExclusion(a, b);
        if (adjacent && !restart && dataReason is null && a.Phase is "heat" or "dhw" or "cooling"
            && !a.Running && a.ThermalWatts == 0)
        {
            var seconds = Math.Max(0, Math.Min(To, until) - Math.Max(From, a.Time));
            if (seconds > 0) { standby += a.ElectricalWatts!.Value * seconds / 3600000d; standbyKnown = true; }
        }
        Pieces(a.Time, until, (day, start, end) => {
            if (a.Phase != "heat") return;
            var seconds = end - start;
            if (a.MissingSourceFrame) {
                day.Exclude("invalidPower", seconds);
                if (adjacent && !restart && forcedReason is null && dataReason is "invalidPower" or "unknownAuxiliary")
                    day.UnassignedIncomplete.Add(a, b, seconds);
                return;
            }
            var source = Identity(a, start, end);
            if (source is null) { day.Exclude(a.ElectricalSource is null || a.Generation is null ? "invalidSource" : "sourceLimit", seconds); return; }
            if (!day.Groups.TryGetValue(source.Id, out var group)) day.Groups[source.Id] = group = new();
            group.Observed += seconds;
            var reason = forcedReason ?? (!adjacent ? "dataGap" : restart ? "restart" : dataReason);
            if (reason is not null || !RecordedEnergyPair.Power(a.AuxiliaryWatts))
            {
                reason ??= "unknownAuxiliary";
                day.Exclude(reason, seconds);
                // Only genuinely paired components of a known mode/source may
                // be shown as partial energy; never integrate over a gap.
                if (adjacent && !restart && reason is "invalidPower" or "unknownAuxiliary")
                    group.Incomplete.Add(a, b, seconds);
                return;
            }
            if (Weather(frame.OutsideTemperatureC)) {
                group.Weather.Add(a, b, seconds);
                if (context is not null) group.Weather.Flow.Add(frame, start, end, context);
            }
            else { group.NoWeather.Add(a, b, seconds); day.Exclude("missingOutdoorTemperature", seconds); }
        });
    }
    public OutdoorEfficiencyResult Finish()
    {
        if (result is not null) return result;
        if (restored && restoredDays.Count != days.Length) throw new InvalidOperationException("Incomplete diagnostic day aggregation.");
        if (!restored && previous is { } last)
        {
            var until = Math.Min(To, last.Energy.ExpectedNext);
            Metadata(last, until);
            Energy(last, last, until, "unpairedSample");
            Gap(last.Energy.ExpectedNext, To);
        }
        else if (!restored) Gap(From, To);
        FlushUnknown();
        var bins = new Dictionary<(string Source, double Lower), (Totals Energy, HashSet<string> Dates, long Observed)>();
        var rows = new List<OutdoorDay>();
        var allClassed = new Totals(); var allUnclassified = new Totals(); var allIncomplete = new Totals();
        foreach (var day in days)
        {
            var temperature = day.Hours.Values.Sum(h => h.Seconds);
            var mean = day.Hours.Count > 0 ? day.Hours.Values.Average(h => h.Sum / h.Seconds) : (double?)null;
            var qualified = temperature >= 72000;
            var groups = new List<OutdoorSourceDay>();
            allIncomplete.Merge(day.UnassignedIncomplete);
            foreach (var (id, g) in day.Groups)
            {
                var classed = qualified ? g.Weather : new Totals();
                var unclassified = new Totals(); unclassified.Merge(g.NoWeather);
                if (!qualified) { unclassified.Merge(g.Weather); day.Exclude("insufficientWeatherDay", g.Weather.Seconds); }
                allClassed.Merge(classed); allUnclassified.Merge(unclassified); allIncomplete.Merge(g.Incomplete);
                groups.Add(new(id, g.Observed, classed.Result(), unclassified.Result() with { RatioAllowed = false }, g.Incomplete.Result() with { Complete = false }) {
                    Flow = context is null ? null : classed.Flow.Result() });
                if (qualified && (classed.Input > 0 || classed.Heat > 0))
                {
                    var key = (id, ClassLower(mean!.Value));
                    if (!bins.TryGetValue(key, out var bin)) bin = (new(), [], 0);
                    bin.Energy.Merge(classed); bin.Dates.Add(day.Window.Date); bin.Observed += g.Observed;
                    bins[key] = bin;
                }
            }
            var unknown = Math.Max(0, day.Window.To - day.Window.From - day.Recorded) + day.Unknown;
            rows.Add(new(day.Window.Date, day.Window.From, day.Window.To, mean, temperature,
                day.TemperatureIntervals, qualified, day.Heating, unknown, day.Outage, groups,
                day.Excluded.Where(e => e.Value > 0).OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => new EfficiencyExclusion(e.Key, e.Value)).ToArray()) {
                    UnassignedIncomplete = day.UnassignedIncomplete.Intervals > 0 ? day.UnassignedIncomplete.Result() with { Complete = false } : null });
        }
        return result = new(From, To, To - From, rows.Sum(d => d.TemperatureSeconds), rows.Sum(d => d.ObservedHeatingSeconds),
            rows.Sum(d => d.UnknownStateSeconds), rows.Sum(d => d.SystemOutageSeconds), standbyKnown ? standby : null, allClassed.Result() with { RatioAllowed = false },
            allUnclassified.Result() with { RatioAllowed = false }, allIncomplete.Result() with { Complete = false },
            sources.Values.Select(s => new OutdoorSource(s.Id, s.Name, s.Generation, s.From, s.To) { Provenance = s.Ledger.Result() }).ToArray(),
            bins.OrderBy(b => b.Key.Lower).ThenBy(b => b.Key.Source).Select(b => new OutdoorBin(b.Key.Source,
                b.Key.Lower, b.Key.Lower + 2, b.Value.Dates.Count, b.Value.Observed, b.Value.Energy.Result(), b.Value.Dates.Order().ToArray()) {
                    Flow = context is null ? null : b.Value.Energy.Flow.Result() }).ToArray(), rows);
    }
}
