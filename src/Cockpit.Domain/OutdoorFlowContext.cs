namespace Cockpit.Domain;

public sealed record FlowContextSegment(long From, long To, double? ActualC, double? TargetC);

public sealed record OutdoorFlowContext(long ActiveSeconds, long UnknownActivitySeconds,
    long ActualSeconds, long TargetSeconds, long PairedSeconds, long DerivedSeconds,
    double? ActualMeanC, double? TargetMeanC, double? PairedActualMeanC, double? PairedTargetMeanC)
{
    public const long MinimumComparisonSeconds = 3600;
    public const double MinimumComparisonCoverage = .8;
    public double? DifferenceK => PairedActualMeanC - PairedTargetMeanC;
    public bool ComparisonReady => UnknownActivitySeconds == 0 && PairedSeconds >= MinimumComparisonSeconds && PairedSeconds >= ActiveSeconds * MinimumComparisonCoverage;
    public IReadOnlyList<string> ComparisonIssues {
        get {
            var reasons = new List<string>();
            if (UnknownActivitySeconds > 0) reasons.Add("unknownActivity");
            if (ActiveSeconds == 0) reasons.Add("noActiveHeating");
            else {
                if (PairedSeconds < MinimumComparisonSeconds) reasons.Add("flowTooShort");
                if (PairedSeconds < ActiveSeconds * MinimumComparisonCoverage) reasons.Add("flowCoverage");
            }
            return reasons;
        }
    }
}

// Context is intersected with existing complete weather/energy intervals;
// it never creates timestamps or eligibility rules for the energy integrator.
internal sealed class OutdoorFlowTotals
{
    private long active, unknown, actual, target, paired, derived;
    private double actualSum, targetSum, pairedActual, pairedTarget;
    private int cursor;
    private static bool Valid(double? value) => value is >= 0 and <= 80;

    public void Add(DiagnosticFrame row, long from, long to, IReadOnlyList<FlowContextSegment> segments)
    {
        if (row.Phase == "defrost") return;
        if (row.CompressorRunning is null) { unknown += to - from; return; }
        if (row.CompressorRunning != true) return;
        active += to - from;
        if (row.Energy.DerivedMode) derived += to - from;
        while (cursor < segments.Count && segments[cursor].To <= from) cursor++;
        for (var i = cursor; i < segments.Count && segments[i].From < to; i++)
        {
            var s = segments[i]; var seconds = Math.Min(to, s.To) - Math.Max(from, s.From);
            if (seconds <= 0) continue;
            var a = Valid(s.ActualC); var b = Valid(s.TargetC);
            if (a) { actual += seconds; actualSum += s.ActualC!.Value * seconds; }
            if (b) { target += seconds; targetSum += s.TargetC!.Value * seconds; }
            if (a && b) { paired += seconds; pairedActual += s.ActualC!.Value * seconds; pairedTarget += s.TargetC!.Value * seconds; }
        }
    }
    public void Merge(OutdoorFlowTotals other)
    {
        active += other.active; unknown += other.unknown; actual += other.actual; target += other.target;
        paired += other.paired; derived += other.derived; actualSum += other.actualSum; targetSum += other.targetSum;
        pairedActual += other.pairedActual; pairedTarget += other.pairedTarget;
    }
    public FlowTotalsState Export() => new(active, unknown, actual, target, paired, derived, actualSum, targetSum, pairedActual, pairedTarget);
    public void Restore(FlowTotalsState state)
    {
        active += state.Active; unknown += state.Unknown; actual += state.Actual; target += state.Target;
        paired += state.Paired; derived += state.Derived; actualSum += state.ActualSum; targetSum += state.TargetSum;
        pairedActual += state.PairedActual; pairedTarget += state.PairedTarget;
    }
    public OutdoorFlowContext Result() => new(active, unknown, actual, target, paired, derived,
        actual > 0 ? actualSum / actual : null, target > 0 ? targetSum / target : null,
        paired > 0 ? pairedActual / paired : null, paired > 0 ? pairedTarget / paired : null);
}
