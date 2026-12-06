namespace Cockpit.Domain;

public readonly record struct CycleObservation(long Time, long ExpectedNext, bool? Running, bool? Defrost, int? Mode, int? Valve)
{
    public double? HeatingWatts { get; init; }
    public double? HotWaterWatts { get; init; }
}
public sealed record CyclePhase(long From, long To, string Phase)
{
    public CyclePhase(long from, long to, string phase, double? heatingWatts, double? hotWaterWatts, bool recordedDefrost = false) : this(from, to, phase)
    {
        ThermalPhase = CyclePhaseAssignment.FromHeatChannels(heatingWatts, hotWaterWatts);
        RecordedDefrost = recordedDefrost;
    }
    internal string? ThermalPhase { get; init; }
    public string? AssignmentBasis { get; init; }
    internal long SourceFrom { get; init; } = From;
    internal long SourceTo { get; init; } = To;
    internal long HeldRunSeconds { get; init; }
    internal long HeldDefrostSeconds { get; init; }
    internal bool RecordedDefrost { get; init; }
    public bool Derived { get; init; }
    public string? OriginalPhase { get; init; }
}
public sealed record CycleRun(long From, long To, string Kind)
{
    public long HeatingSeconds { get; init; }
    public long HotWaterSeconds { get; init; }
    public long CoolingSeconds { get; init; }
    public long DefrostSeconds { get; init; }
    public long UnknownSeconds { get; init; }
    public long UnknownDefrostSeconds { get; init; }
    public bool Counted { get; init; } = true;
    public bool Uncertain { get; init; }
    public long ObservationGapSeconds { get; init; }
    public bool DefrostRelatedStart { get; init; }
    public bool Short { get; init; }
    public bool Critical { get; init; }
}
public sealed record ShortCycleFinding(int MinimumRunSeconds, int EligibleRuns, int ShortRuns,
    long CoveredSeconds, long ExpectedSeconds, bool HasIncompleteRuns, string Status, string ReasonCode)
{
    public string RuleId => "compressor-short-runs";
    public string MethodVersion => "4";
    public int GapToleranceSeconds => CompressorRunTracker.GapToleranceSeconds;
    public int CriticalRunSeconds => CompressorRunTracker.CriticalSeconds;
    public int ExcludedDefrostRuns { get; init; }
    public int EvaluatedStarts { get; init; }
    public int CriticalRuns { get; init; }
    public int AssessmentCriticalRuns { get; init; }
    public int MaxStartsPerHour { get; init; }
    public long AssessmentFrom { get; init; }
    public long AssessmentTo { get; init; }
}
public sealed record CycleResult(
    int Starts, int HeatingStarts, int HotWaterStarts, int DefrostStarts, int OtherStarts,
    int CompleteRuns, long? ShortestPauseSeconds, int Defrosts,
    long RunSeconds, long HeatingSeconds, long HotWaterSeconds, long DefrostRunSeconds, long OtherRunSeconds,
    long DefrostSeconds, long UnknownCompressorSeconds, long UnknownDefrostSeconds,
    IReadOnlyList<CyclePhase> Timeline, bool TimelineTruncated,
    long CompleteRunSeconds, long? ShortestRunSeconds, long? LongestRunSeconds,
    IReadOnlyList<CycleRun> RecentRuns, ShortCycleFinding ShortCycling)
{
    public int CoolingStarts { get; init; }
    public long CoolingSeconds { get; init; }
    public long UnknownOperatingSeconds { get; init; }
    public long MeasuredRuntimeSeconds { get; init; }
    public long DerivedRuntimeSeconds { get; init; }
    public long DerivedOtherSeconds { get; init; }
    public long SystemOutageSeconds { get; init; }
    public long EstimatedRuntimeSeconds { get; init; }
    public long EstimatedDefrostSeconds { get; init; }
    public long DerivedHeatingSeconds { get; init; }
    public long DerivedHotWaterSeconds { get; init; }
    public long DerivedCoolingSeconds { get; init; }
    public long DerivedDefrostSeconds { get; init; }
    public int RecordedFinishedRuns { get; init; }
}

// Recorded intervals remain explicit in the timeline; the separate upstream
// tracker holds states through gaps and marks long-gap runs uncertain.
public sealed class CycleAnalysis
{
    private const int TimelineLimit = 2000;
    private readonly long from, to, observedTo;
    private readonly int minimumRunSeconds;
    private readonly CompressorRunTracker tracker;
    private readonly List<CyclePhase> timeline = [];
    private CycleObservation? previous;
    private long run, heat, water, cooling, defrostRun, otherRun, defrost, unknownCompressor, unknownDefrost, unknownOperatingSeconds;
    private bool truncated;
    private bool heldRunning, heldDefrost;

    public CycleAnalysis(long from, long to, int minimumRunSeconds = 600, long? now = null)
    {
        this.from = from; this.to = to; this.minimumRunSeconds = minimumRunSeconds;
        observedTo = Math.Min(to, now ?? to);
        tracker = new(from, to, minimumRunSeconds, now);
    }

    public void Observe(CycleObservation current)
    {
        if (previous is not { } last) AddDuration(from, current.Time, null, null, "gap");
        else if (last.ExpectedNext <= current.Time)
        {
            AddDuration(last.Time, last.ExpectedNext, last.Running, last.Defrost, Phase(last), CompressorRunTracker.Activity(last), CyclePhaseAssignment.FromHeatChannels(last.HeatingWatts, last.HotWaterWatts));
            if (last.ExpectedNext < current.Time)
            {
                AddDuration(last.ExpectedNext, current.Time, null, null, "gap");
                tracker.Observe(new(last.ExpectedNext, current.Time, null, null, null, null));
            }
        }
        else AddDuration(last.Time, current.Time, null, null, "gap");
        tracker.Observe(current);
        previous = current;
    }

    public CycleResult Finish(long? contextTo = null)
    {
        var contextEnd = Math.Max(observedTo, contextTo ?? observedTo);
        if (previous is { } last && last.Time < contextEnd)
        {
            AddDuration(last.Time, Math.Min(contextEnd, last.ExpectedNext), last.Running, last.Defrost, Phase(last), CompressorRunTracker.Activity(last), CyclePhaseAssignment.FromHeatChannels(last.HeatingWatts, last.HotWaterWatts));
            if (last.ExpectedNext < contextEnd)
            {
                AddDuration(last.ExpectedNext, contextEnd, null, null, "gap");
                tracker.Observe(new(last.ExpectedNext, observedTo, null, null, null, null));
            }
        }
        else if (previous is null) AddDuration(from, to, null, null, "gap");
        var stats = tracker.Finish();
        var inferred = Math.Max(0, stats.RuntimeSeconds - run);
        var assignedTimeline = CyclePhaseAssignment.Assign(timeline)
            .Where(p => p.To > from && p.From < observedTo)
            .Select(p => {
                var start = Math.Max(from, p.From);
                var end = Math.Min(observedTo, p.To);
                return p with { From = start, To = end,
                    HeldRunSeconds = p.HeldRunSeconds > 0 ? end - start : 0,
                    HeldDefrostSeconds = p.HeldDefrostSeconds > 0 ? end - start : 0 };
            }).ToArray();
        truncated = assignedTimeline.Length > TimelineLimit;
        var outages = assignedTimeline.Where(p => p.Phase == "outage").ToArray();
        var outageUnknown = outages.Where(p => p.OriginalPhase == "unknown").Sum(p => p.To - p.From);
        var outageHeldRuntime = outages.Sum(p => p.HeldRunSeconds);
        var outageRuntime = outageUnknown + outageHeldRuntime;
        var outageDefrost = outages.Sum(p => p.HeldDefrostSeconds);
        var derived = assignedTimeline.Where(p => p.Derived).ToArray();
        long Derived(string phase) => derived.Where(p => p.Phase == phase).Sum(p => p.To - p.From);
        var derivedHeat = Derived("heating");
        var derivedWater = Derived("hotWater");
        var derivedCooling = Derived("cooling");
        var derivedDefrost = Derived("defrost");
        var assignedUnknown = derived.Where(p => p.OriginalPhase == "unknown").Sum(p => p.To - p.From);
        var gaps = derived.Where(p => p.OriginalPhase == "gap").ToArray();
        var additionalRuntime = gaps.Sum(p => p.To - p.From - p.HeldRunSeconds);
        var assignedHeldRuntime = gaps.Sum(p => p.HeldRunSeconds);
        var adjustedDefrost = stats.DefrostSeconds + derivedDefrost - derived.Sum(p => p.HeldDefrostSeconds) - outageDefrost;
        var correctedRuntime = stats.RuntimeSeconds + additionalRuntime - outageRuntime;
        var derivedRuntime = inferred + additionalRuntime - outageHeldRuntime + assignedUnknown;
        var unassignedOperating = unknownOperatingSeconds - assignedUnknown - outageUnknown;
        var partial = unknownCompressor > 0 || unknownOperatingSeconds > 0 || stats.HasIncompleteRuns;
        var status = stats.Conspicuous ? "attention" : stats.ShortCycleEligibleRuns == 0 ? "notAssessable"
            : partial ? "partialData" : stats.ShortRuns > 0 ? "observedShortRuns" : "noShortRuns";
        var reason = stats.Conspicuous ? "cyclingTriggers" : stats.ShortCycleEligibleRuns == 0 ? "noEligibleRuns"
            : partial ? "incompleteCoverage" : stats.ShortRuns > 0 ? "shortRuns" : "noShortRuns";
        return new(stats.Starts, stats.HeatingStarts, stats.HotWaterStarts, stats.DefrostStarts, stats.OtherStarts,
            stats.EligibleRuns, stats.ShortestPause, stats.Defrosts, correctedRuntime, heat + derivedHeat, water + derivedWater, defrostRun + derivedDefrost, otherRun + inferred - assignedUnknown - assignedHeldRuntime - outageRuntime,
            adjustedDefrost, unknownCompressor, unknownDefrost, DisplayTimeline(assignedTimeline), truncated,
            stats.EligibleSeconds, stats.ShortestRun, stats.LongestRun, stats.RecentRuns,
            new(minimumRunSeconds, stats.ShortCycleEligibleRuns, stats.ShortRuns,
                Math.Max(0, observedTo - from) - unknownCompressor - unknownOperatingSeconds, to - from, stats.HasIncompleteRuns, status, reason) {
                    ExcludedDefrostRuns = stats.ExcludedDefrostRuns, EvaluatedStarts = stats.Starts - stats.DefrostStarts,
                    CriticalRuns = stats.CriticalRuns, MaxStartsPerHour = stats.MaxStartsPerHour,
                    AssessmentCriticalRuns = stats.AssessmentCriticalRuns, AssessmentFrom = observedTo - 86400, AssessmentTo = observedTo
                }) {
                    CoolingStarts = stats.CoolingStarts, CoolingSeconds = cooling + derivedCooling, UnknownOperatingSeconds = unassignedOperating,
                    DerivedHeatingSeconds = derivedHeat, DerivedHotWaterSeconds = derivedWater,
                    DerivedCoolingSeconds = derivedCooling, DerivedDefrostSeconds = derivedDefrost,
                    MeasuredRuntimeSeconds = correctedRuntime - derivedRuntime, DerivedRuntimeSeconds = derivedRuntime,
                    DerivedOtherSeconds = derivedRuntime - derivedHeat - derivedWater - derivedCooling - derivedDefrost,
                    SystemOutageSeconds = outages.Sum(p => p.To - p.From),
                    EstimatedRuntimeSeconds = inferred + additionalRuntime - outageHeldRuntime, EstimatedDefrostSeconds = Math.Max(0, adjustedDefrost - defrost),
                    RecordedFinishedRuns = stats.FinishedRuns
                };
    }

    private static IReadOnlyList<CyclePhase> DisplayTimeline(IReadOnlyList<CyclePhase> phases)
    {
        var display = new List<CyclePhase>();
        foreach (var phase in phases)
        {
            // A recorded defrost event remains visible without inventing
            // compressor runtime. Outage classification takes precedence.
            var visible = phase.Phase == "gap" && phase.RecordedDefrost
                ? phase with { Phase = "defrost" } : phase;
            if (phase.Phase == "outage" && display.LastOrDefault() is { Phase: "outage" } last && last.To == phase.From)
                display[^1] = last with { To = phase.To };
            else display.Add(visible);
        }
        return Array.AsReadOnly(display.Take(TimelineLimit).ToArray());
    }

    private static string Phase(CycleObservation row) => row.Running is null ? "gap" : row.Defrost == true ? "defrost"
        : row.Running == false ? "off" : CompressorRunTracker.Activity(row) ?? "unknown";

    private void AddDuration(long start, long end, bool? running, bool? thawing, string phase, string? activity = null, string? thermalPhase = null)
    {
        if (running.HasValue) heldRunning = running.Value;
        if (activity is not null) heldDefrost = activity == "defrost";
        if (end <= start) return;
        var fullSeconds = end - start;
        var heldRun = phase == "gap" && heldRunning ? fullSeconds : 0;
        var heldThaw = heldDefrost ? fullSeconds : 0;
        if (timeline.LastOrDefault() is { } last && last.To == start && last.Phase == phase && last.ThermalPhase == thermalPhase
            && last.RecordedDefrost == (thawing == true)
            && (last.HeldRunSeconds > 0) == (heldRun > 0) && (last.HeldDefrostSeconds > 0) == (heldThaw > 0))
            timeline[^1] = last with { To = end, SourceTo = end, HeldRunSeconds = last.HeldRunSeconds + heldRun, HeldDefrostSeconds = last.HeldDefrostSeconds + heldThaw };
        else timeline.Add(new(start, end, phase) { ThermalPhase = thermalPhase, HeldRunSeconds = heldRun, HeldDefrostSeconds = heldThaw, RecordedDefrost = thawing == true });
        start = Math.Max(from, start);
        end = Math.Min(observedTo, end);
        if (end <= start) return;
        var seconds = end - start;
        if (running is null) unknownCompressor += seconds;
        if (thawing is null) unknownDefrost += seconds;
        else if (thawing == true) defrost += seconds;
        if (running == true)
        {
            if (phase == "unknown") unknownOperatingSeconds += seconds;
            run += seconds;
            if (phase == "defrost") defrostRun += seconds;
            else if (phase == "heating") heat += seconds;
            else if (phase == "hotWater") water += seconds;
            else if (phase == "cooling") cooling += seconds;
            else otherRun += seconds;
        }
    }
}
