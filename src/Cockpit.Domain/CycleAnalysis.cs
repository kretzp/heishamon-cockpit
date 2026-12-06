namespace Cockpit.Domain;

public readonly record struct CycleObservation(long Time, long ExpectedNext, bool? Running, bool? Defrost, int? Mode, int? Valve);
public sealed record CyclePhase(long From, long To, string Phase);
public sealed record CycleResult(
    int Starts, int HeatingStarts, int HotWaterStarts, int DefrostStarts, int OtherStarts,
    int CompleteRuns, long? ShortestPauseSeconds, int Defrosts,
    long RunSeconds, long HeatingSeconds, long HotWaterSeconds, long DefrostRunSeconds, long OtherRunSeconds,
    long DefrostSeconds, long UnknownCompressorSeconds, long UnknownDefrostSeconds,
    IReadOnlyList<CyclePhase> Timeline, bool TimelineTruncated);

// Each pair covers [previous.Time, current.Time) only when the samples are consecutive.
// Edges and duration are tracked separately for compressor and defrost.
public sealed class CycleAnalysis(long from, long to)
{
    private const int TimelineLimit = 2000;
    private readonly List<CyclePhase> timeline = [];
    private CycleObservation? previous;
    private long? runStarted, pauseStarted, shortestPause;
    private long? cursor;
    private long run, heat, water, defrostRun, otherRun, defrost, unknownCompressor, unknownDefrost;
    private int starts, heatStarts, waterStarts, defrostStarts, otherStarts, completeRuns, defrosts;
    private bool truncated;

    public void Observe(CycleObservation current)
    {
        if (previous is not { } last)
            AddDuration(from, current.Time, null, null, "gap");
        else
        {
            var consecutive = last.ExpectedNext == current.Time;
            var running = consecutive && current.Running.HasValue ? last.Running : null;
            var thawing = consecutive && current.Defrost.HasValue ? last.Defrost : null;
            AddDuration(last.Time, current.Time, running, thawing,
                thawing == true ? "defrost" : running is null ? "gap" : running == true && thawing is null ? "unknown" : Phase(last));

            if (running is null)
                runStarted = pauseStarted = null;
            else if (running == false && current.Running == true)
            {
                if (InWindow(current.Time))
                {
                    starts++;
                    switch (Phase(current))
                    {
                        case "heating": heatStarts++; break;
                        case "hotWater": waterStarts++; break;
                        case "defrost": defrostStarts++; break;
                        default: otherStarts++; break;
                    }
                    if (pauseStarted is { } stop)
                        shortestPause = Math.Min(shortestPause ?? long.MaxValue, current.Time - stop);
                    runStarted = current.Time;
                }
                pauseStarted = null;
            }
            else if (running == true && current.Running == false)
            {
                if (current.Time <= to && runStarted.HasValue) completeRuns++;
                runStarted = null;
                pauseStarted = InWindow(current.Time) ? current.Time : null;
            }

            if (thawing == false && current.Defrost == true && InWindow(current.Time)) defrosts++;
        }
        previous = current;
    }

    public CycleResult Finish()
    {
        AddDuration(cursor ?? from, to, null, null, "gap");
        return new(starts, heatStarts, waterStarts, defrostStarts, otherStarts,
            completeRuns, shortestPause, defrosts, run, heat, water, defrostRun, otherRun,
            defrost, unknownCompressor, unknownDefrost, timeline.AsReadOnly(), truncated);
    }

    private bool InWindow(long time) => time >= from && time < to;

    private static string Phase(CycleObservation row)
    {
        if (row.Defrost == true) return "defrost";
        if (row.Running == false) return "off";
        if (row.Defrost != false) return "unknown";
        if (row.Valve == 0 && row.Mode is 0 or 2 or 4 or 6) return "heating";
        if (row.Valve == 1 && row.Mode is 3 or 4 or 5 or 6 or 8) return "hotWater";
        return "unknown";
    }

    private void AddDuration(long start, long end, bool? running, bool? thawing, string phase)
    {
        start = Math.Max(from, start);
        end = Math.Min(to, end);
        if (end <= start) return;
        var seconds = end - start;
        cursor = end;
        if (running is null) unknownCompressor += seconds;
        if (thawing is null) unknownDefrost += seconds;
        else if (thawing == true) defrost += seconds;
        if (running == true)
        {
            run += seconds;
            if (phase == "defrost") defrostRun += seconds;
            else if (phase == "heating") heat += seconds;
            else if (phase == "hotWater") water += seconds;
            else otherRun += seconds;
        }
        if (truncated) return;
        if (timeline.LastOrDefault() is { } last && last.To == start && last.Phase == phase)
            timeline[^1] = last with { To = end };
        else if (timeline.Count < TimelineLimit)
            timeline.Add(new(start, end, phase));
        else
            truncated = true;
    }
}
