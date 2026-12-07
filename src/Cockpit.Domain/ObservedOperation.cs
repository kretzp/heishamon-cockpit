namespace Cockpit.Domain;

public sealed record ObservedOperationEvidence(long LongestRunningSeconds, int RegularStops, long UnknownSeconds, int MinimumSeconds)
{
    public bool SustainedOperation => LongestRunningSeconds >= MinimumSeconds && RegularStops == 0;
    public string MethodVersion => "observed-operation-v1";
}

// Original recorded states only: defrost pauses the counter; ordinary off and
// unknown break the chain. No inferred runtime or lookahead supplies evidence.
public sealed class ObservedOperationAnalysis(long from, long to, int minimumSeconds = 600)
{
    private DiagnosticFrame? previous;
    private readonly long windowFrom = from;
    private long cursor = from, running, longest, unknown;
    private int stops;
    private ObservedOperationEvidence? result;

    public void Observe(DiagnosticFrame row)
    {
        if (result is not null) return;
        if (previous is { } before) Add(before, row.Energy.Time);
        previous = row;
    }

    private void Add(DiagnosticFrame row, long next)
    {
        var start = Math.Max(windowFrom, row.Energy.Time);
        var end = Math.Min(to, Math.Min(next, row.Energy.ExpectedNext));
        if (end <= start) return;
        if (start > cursor) { unknown += start - cursor; running = 0; }
        var seconds = end - start;
        if (row.CompressorRunning is null || row.ReportedDefrost is null)
        { unknown += seconds; running = 0; }
        else if (row.ReportedDefrost == true) { /* Observed defrost adds no qualifying time. */ }
        else if (row.CompressorRunning == true)
        { running += seconds; longest = Math.Max(longest, running); }
        else
        {
            if (running > 0) stops++;
            running = 0;
        }
        cursor = end;
    }

    public ObservedOperationEvidence Finish()
    {
        if (result is not null) return result;
        if (previous is { } final) Add(final, to);
        if (cursor < to) unknown += to - cursor;
        return result = new(longest, stops, unknown, minimumSeconds);
    }
}
