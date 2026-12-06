namespace Cockpit.Domain;

// Adapted from Wärmewacht v0.23.3 RunTracker and cycle_stats.
// See THIRD-PARTY-NOTICES.md and third-party/Waermewacht-LICENSE.txt.
public sealed record CompressorCycleStatistics
{
    public int Starts { get; init; }
    public int HeatingStarts { get; init; }
    public int HotWaterStarts { get; init; }
    public int CoolingStarts { get; init; }
    public int DefrostStarts { get; init; }
    public int OtherStarts { get; init; }
    public long RuntimeSeconds { get; init; }
    public int FinishedRuns { get; init; }
    public int EligibleRuns { get; init; }
    public int ShortCycleEligibleRuns { get; init; }
    public int ExcludedDefrostRuns { get; init; }
    public long EligibleSeconds { get; init; }
    public long? ShortestRun { get; init; }
    public long? LongestRun { get; init; }
    public long? ShortestPause { get; init; }
    public int ShortRuns { get; init; }
    public int CriticalRuns { get; init; }
    public int AssessmentCriticalRuns { get; init; }
    public int MaxStartsPerHour { get; init; }
    public int Defrosts { get; init; }
    public long DefrostSeconds { get; init; }
    public bool HasIncompleteRuns { get; init; }
    public IReadOnlyList<CycleRun> RecentRuns { get; init; } = [];
    public bool Conspicuous => MaxStartsPerHour > 3 || AssessmentCriticalRuns >= 3;
}

public sealed class CompressorRunTracker(long from, long to, int shortSeconds = 600, long? now = null)
{
    private long Hi => Math.Min(to, now ?? to);
    public const int GapToleranceSeconds = 300;
    public const int CriticalSeconds = 360;
    private readonly Queue<CycleRun> recent = new();
    private readonly Queue<long> startsInHour = new();
    private readonly Dictionary<string, int> starts = new();
    private bool? compressor;
    private string? activity;
    private bool activityKnown, defrostKnown;
    private bool? defrostState;
    private long? defrostUnknownSince;
    private long? advanced, unknownSince, activityUnknownSince, openDefrost;
    private Run? current, previousFinished;
    private long runtime, defrostSeconds, eligibleSeconds;
    private long? shortestRun, longestRun, shortestPause;
    private int finished, eligible, shortCycleEligible, excludedDefrostRuns, shortRuns, criticalRuns, assessmentCriticalRuns, maxStartsPerHour, defrosts;
    private bool incomplete;

    private sealed class Run(long start, bool counted, bool uncertain, bool defrostRelatedStart)
    {
        public readonly long Start = start;
        public readonly bool Counted = counted;
        public readonly bool DefrostRelatedStart = defrostRelatedStart;
        public bool Uncertain = uncertain;
        public long? End;
        public long Heat, Water, Cooling, Defrost, Unknown, UnknownDefrost, Gap;
    }

    public void Observe(CycleObservation observation)
    {
        var at = observation.Time;
        Advance(at);
        if (observation.Defrost is { } knownDefrost)
        {
            defrostState = knownDefrost;
            defrostUnknownSince = null;
        }
        else defrostUnknownSince ??= at;
        var defrostActive = defrostState == true
            && (defrostUnknownSince is null || at - defrostUnknownSince <= GapToleranceSeconds);
        var nextActivity = Activity(observation);
        if (nextActivity is null)
        {
            activityKnown = false;
            activityUnknownSince ??= at;
        }
        else
        {
            if (nextActivity == "defrost" && activity != "defrost")
            {
                openDefrost = at;
                if (InWindow(at)) defrosts++;
            }
            else if (nextActivity != "defrost") openDefrost = null;
            activity = nextActivity; activityKnown = true; activityUnknownSince = null;
        }
        defrostKnown = observation.Defrost.HasValue;
        if (observation.Running is not { } on) { unknownSince ??= at; return; }
        var longGap = unknownSince.HasValue && at - unknownSince.Value > GapToleranceSeconds;
        unknownSince = null;
        if (on)
        {
            if (current is not null) current.Uncertain |= longGap;
            else
            {
                current = new(at, compressor == false, longGap, compressor == false && defrostActive);
                if (current.Counted)
                {
                    var startKind = current.DefrostRelatedStart ? "defrost" : activity == "defrost" ? "unknown" : activity ?? "unknown";
                    if (InWindow(at)) starts[startKind] = starts.GetValueOrDefault(startKind) + 1;
                    if (!current.DefrostRelatedStart && at >= Hi - 86400 && at < Hi)
                    {
                        while (startsInHour.TryPeek(out var first) && at - first >= 3600) startsInHour.Dequeue();
                        startsInHour.Enqueue(at); maxStartsPerHour = Math.Max(maxStartsPerHour, startsInHour.Count);
                    }
                    if (InWindow(at) && previousFinished is { End: { } stop, Uncertain: false } && !current.Uncertain)
                        shortestPause = Math.Min(shortestPause ?? long.MaxValue, at - stop);
                }
            }
        }
        else if (current is { } ended)
        {
            ended.End = at; ended.Uncertain |= longGap;
            Complete(ended); previousFinished = ended; current = null;
        }
        compressor = on;
    }

    public CompressorCycleStatistics Finish()
    {
        if (!advanced.HasValue || advanced < Hi) Advance(Hi);
        return new() {
            Starts = starts.Values.Sum(), HeatingStarts = starts.GetValueOrDefault("heating"),
            HotWaterStarts = starts.GetValueOrDefault("hotWater"), CoolingStarts = starts.GetValueOrDefault("cooling"),
            DefrostStarts = starts.GetValueOrDefault("defrost"), OtherStarts = starts.GetValueOrDefault("unknown"),
            RuntimeSeconds = runtime, FinishedRuns = finished, EligibleRuns = eligible, EligibleSeconds = eligibleSeconds,
            ShortCycleEligibleRuns = shortCycleEligible, ExcludedDefrostRuns = excludedDefrostRuns,
            ShortestRun = shortestRun, LongestRun = longestRun, ShortestPause = shortestPause,
            ShortRuns = shortRuns, CriticalRuns = criticalRuns, AssessmentCriticalRuns = assessmentCriticalRuns,
            MaxStartsPerHour = maxStartsPerHour, Defrosts = defrosts, DefrostSeconds = defrostSeconds,
            HasIncompleteRuns = incomplete || current is not null && current.Start < Hi,
            RecentRuns = recent.ToArray()
        };
    }

    private void Advance(long at)
    {
        if (advanced is not { } last) { advanced = at; return; }
        if (at <= last) return;
        var seconds = at - last;
        var overlap = Math.Max(0, Math.Min(at, Hi) - Math.Max(last, from));
        if (openDefrost.HasValue) defrostSeconds += overlap;
        if (current is { } run)
        {
            runtime += overlap;
            if (unknownSince.HasValue) run.Gap += seconds;
            if (unknownSince is { } missing && at - missing > GapToleranceSeconds
                || activityUnknownSince is { } absent && absent >= run.Start && at - absent > GapToleranceSeconds)
                run.Uncertain = true;
            if (!defrostKnown) run.UnknownDefrost += seconds;
            switch (activityKnown ? activity : null)
            {
                case "heating": run.Heat += seconds; break;
                case "hotWater": run.Water += seconds; break;
                case "cooling": run.Cooling += seconds; break;
                case "defrost": run.Defrost += seconds; break;
                default: run.Unknown += seconds; break;
            }
        }
        advanced = at;
    }

    private void Complete(Run run)
    {
        var end = run.End!.Value;
        var seconds = end - run.Start;
        var certain = run.Counted && !run.Uncertain;
        var assessable = certain && !run.DefrostRelatedStart;
        if (assessable && end >= Hi - 86400 && end < Hi && seconds < CriticalSeconds) assessmentCriticalRuns++;
        if (!InWindow(end)) return;
        finished++;
        if (run.DefrostRelatedStart) excludedDefrostRuns++;
        if (certain)
        {
            eligible++; eligibleSeconds += seconds;
            shortestRun = Math.Min(shortestRun ?? long.MaxValue, seconds); longestRun = Math.Max(longestRun ?? 0, seconds);
            if (assessable)
            {
                shortCycleEligible++;
                if (seconds < shortSeconds) shortRuns++;
                if (seconds < CriticalSeconds) criticalRuns++;
            }
        }
        else incomplete = true;
        var kinds = new[] { ("heating", run.Heat), ("hotWater", run.Water), ("cooling", run.Cooling), ("defrost", run.Defrost) }
            .Where(item => item.Item2 > 0).Select(item => item.Item1).ToArray();
        if (recent.Count == 50) recent.Dequeue();
        recent.Enqueue(new(run.Start, end, kinds.Length > 1 ? "mixed" : kinds.SingleOrDefault() ?? "unknown") {
            HeatingSeconds = run.Heat, HotWaterSeconds = run.Water, CoolingSeconds = run.Cooling,
            DefrostSeconds = run.Defrost, UnknownSeconds = run.Unknown, UnknownDefrostSeconds = run.UnknownDefrost,
            Counted = run.Counted, Uncertain = run.Uncertain, ObservationGapSeconds = run.Gap, DefrostRelatedStart = run.DefrostRelatedStart,
            Short = assessable && seconds < shortSeconds, Critical = assessable && seconds < CriticalSeconds
        });
    }

    private bool InWindow(long at) => at >= from && at < to;
    public static string? Activity(CycleObservation row) => row.Defrost == true ? "defrost"
        : row.Valve == 1 ? "hotWater" : row.Valve == 0 ? row.Mode is 1 or 5 or 7 ? "cooling" : "heating" : null;
}
