using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class OutdoorComparisonTests
{
    [Theory]
    [InlineData(7200,7200,30,"unknownActivity")]
    [InlineData(2070,2070,0,"flowTooShort")]
    [InlineData(7200,4000,0,"flowCoverage")]
    [InlineData(0,0,0,"noActiveHeating")]
    public void ReportsActualReasonInsteadOfCallingCompleteShortOrUncertainContextGappy(long active,long paired,long unknown,string reason)
    {
        var f=new OutdoorFlowContext(active,unknown,paired,paired,paired,0,30,29,30,29);
        Assert.Equal(new[]{reason},f.ComparisonIssues);
        var p=Profile([]);var bin=p.Bins[0] with { Flow=f };
        p=p with { Bins=[bin] };
        var observation=Assert.Single(Assert.Single(OutdoorComparisonResult.Create(p,p).Classes).A);
        Assert.Contains(reason,observation.Reasons);Assert.DoesNotContain("flowGaps",observation.Reasons);
    }

    [Fact]
    public void SourceLimitDurationSumsOnlyItsOwnDayExclusions()
    {
        var p=Profile([]);var day=p.Days[0];
        p=p with { Days=[day with { Exclusions=[new("sourceLimit",1093260),new("unknown",30)] },day with { Exclusions=[new("sourceLimit",30)] }] };
        Assert.Equal(1093290,p.SourceLimitSeconds);
    }

    [Fact]
    public void SimultaneousContextLimitationsAreAllReported()
    {
        var f=new OutdoorFlowContext(7200,30,2000,2000,2000,0,30,29,30,29);
        Assert.Equal(new[]{"unknownActivity","flowTooShort","flowCoverage"},f.ComparisonIssues);
        Assert.False(f.ComparisonReady);
    }
    private static DiagnosticFrame Frame(long t, bool? running = true, string phase = "heating", bool derived = false) =>
        new(new(t, t + 300, "heat", 1, "alternative-mqtt", "1", 1000, 3000, t + 300, null) {
            AuxiliaryWatts = 0, IsDefrost = phase == "defrost", DerivedMode = derived }, phase, null, false, false, running) {
                OutsideTemperatureC = 1, ReportedDefrost = phase == "defrost" };
    private static OutdoorEfficiencyResult Profile(IReadOnlyList<FlowContextSegment> segments, Func<long, DiagnosticFrame>? row = null)
    {
        var a = new OutdoorEfficiencyAnalysis([new("2026-01-01", 0, 86400)], segments);
        for (long t = 0; t <= 86400; t += 300) a.Observe(row?.Invoke(t) ?? Frame(t));
        return a.Finish();
    }

    [Fact]
    public void ContextHasIndependentAndPairedTimeWeightedMeansWithoutChangingEnergy()
    {
        var p = Profile([new(0, 3600, 30, 28), new(3600, 10800, 36, null)]);
        var flow = Assert.Single(p.Bins).Flow!;
        Assert.Equal(86400, flow.ActiveSeconds); Assert.Equal(10800, flow.ActualSeconds);
        Assert.Equal(34, flow.ActualMeanC); Assert.Equal(28, flow.TargetMeanC);
        Assert.Equal(3600, flow.PairedSeconds); Assert.Equal(30, flow.PairedActualMeanC);
        Assert.Equal(2, flow.DifferenceK); Assert.False(flow.ComparisonReady);
        Assert.Equal(24, p.Classed.ElectricalKwh!.Value, 8);
        Assert.Equal(72, p.Classed.ThermalKwh!.Value, 8);
    }

    [Fact]
    public void DefrostAndIdleAreNotFlowContextAndUnknownActivityCannotImproveCoverage()
    {
        var p = Profile([new(0, 86400, 32, 31)], t => Frame(t,
            running: t < 300 ? null : t < 600 ? false : true, phase: t < 900 && t >= 600 ? "defrost" : "heating", derived: t == 900));
        var flow = Assert.Single(p.Bins).Flow!;
        Assert.Equal(85500, flow.ActiveSeconds); Assert.Equal(300, flow.UnknownActivitySeconds);
        Assert.Equal(85500, flow.PairedSeconds); Assert.Equal(300, flow.DerivedSeconds);
        Assert.False(flow.ComparisonReady); Assert.Equal(300, p.Classed.DefrostSeconds);
    }

    [Theory]
    [InlineData(3599, 0, false)] [InlineData(3600, 0, true)]
    [InlineData(69119, 86400, false)] [InlineData(69120, 86400, true)]
    public void ContextReadinessUsesOneHourAndEightyPercent(long paired, long active, bool ready)
    {
        var f = new OutdoorFlowContext(active == 0 ? paired : active, 0, paired, paired, paired, 0, 30, 29, 30, 29);
        Assert.Equal(ready, f.ComparisonReady);
    }

    [Fact]
    public void ContextValuesOutsideBoundsOrMissingDoNotBecomeZero()
    {
        var flow = Assert.Single(Profile([new(0, 300, -1, 81), new(300, 600, 0, 80)]).Bins).Flow!;
        Assert.Equal(300, flow.ActualSeconds); Assert.Equal(0, flow.ActualMeanC);
        Assert.Equal(80, flow.TargetMeanC); Assert.Equal(-80, flow.DifferenceK);
    }
}
