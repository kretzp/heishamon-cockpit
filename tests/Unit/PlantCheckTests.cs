using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class PlantCheckTests
{
    private static DiagnosticFrame F(long time, bool? heater, string phase = "heating", long step = 30) =>
        new(new(time, time + step, "heat", 4, "external", "1", 800, 3000, time + step, null),
            phase, null, null, heater, true);

    [Fact]
    public void HeaterCoverageClipsWindowAndNeverFillsGaps()
    {
        var a = new HeaterSignalAnalysis(10, 150);
        a.Observe(F(0, true)); a.Observe(F(30, true, "defrost")); a.Observe(F(120, false));
        var r = a.Finish();
        Assert.Equal(80, r.CoveredSeconds); Assert.Equal(50, r.ActiveSeconds);
        Assert.Equal(30, r.DefrostSeconds); Assert.Equal(60, r.UnknownSeconds);
        Assert.Equal(10, r.FirstActive); Assert.Equal(60, r.LastActive);
    }

    [Fact]
    public void PositiveAuxiliaryMeterNeverProvesHeaterSignal()
    {
        var a = new HeaterSignalAnalysis(0, 60);
        a.Observe(F(0, false) with { Energy = F(0, false).Energy with { AuxiliaryWatts = 20 } });
        a.Observe(F(30, false));
        var r = a.Finish();
        Assert.Equal(0, r.ActiveSeconds); Assert.Equal(60, r.CoveredSeconds);
        Assert.Null(r.FirstActive);
    }

    [Fact]
    public void MissingAndUnresolvedContextRemainExplicit()
    {
        var a = new HeaterSignalAnalysis(0, 120);
        a.Observe(F(0, null)); a.Observe(F(30, true, "unknown")); a.Observe(F(60, true, "hotWater"));
        var r = a.Finish();
        Assert.Equal(60, r.ActiveSeconds); Assert.Equal(30, r.UnclassifiedActiveSeconds);
        Assert.Equal(30, r.HotWaterSeconds); Assert.Equal(60, r.UnknownSeconds);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(300)]
    public void HeaterUsesRecordedSamplingPeriodAndDoesNotCountLookahead(int step)
    {
        var a = new HeaterSignalAnalysis(0, step * 2);
        a.Observe(F(0, true, step: step)); a.Observe(F(step, false, step: step));
        a.Observe(F(step * 2, true, step: step)); a.Observe(F(step * 3, true, step: step));
        Assert.Equal(step, a.Finish().ActiveSeconds);
        Assert.Equal(step * 2, a.Finish().CoveredSeconds);
    }

    private static (CycleResult, PeriodEfficiencyResult) Inputs()
    {
        var c = new CycleAnalysis(0, 60, now: 60);
        c.Observe(new(0, 30, true, false, 4, 0)); c.Observe(new(30, 60, true, false, 4, 0));
        var e = new PeriodEfficiencyAnalysis(0, 60);
        foreach (var t in new[] { 0, 30, 60 }) e.Observe(F(t, false).Energy);
        return (c.Finish(), e.Finish());
    }

    [Fact]
    public void NoEligibleRunsIsNotAnAllClearAndNoLowAzAlarmIsInvented()
    {
        var (c, e) = Inputs();
        var r = PlantCheckAnalysis.Evaluate(0, 60, c, e, new(60, 0, 0, 0, 0, 0, null, null));
        Assert.Equal("notAssessable", r.Findings.Single(f => f.RuleId == "compressor-short-runs").Status);
        Assert.Equal("normal", r.Findings.Single(f => f.RuleId == "recorded-energy-coverage").Status);
        Assert.Equal(4, r.Findings.Count);
    }

    [Fact]
    public void PositiveCyclingEvidenceRanksFirstEvenWithMissingData()
    {
        var (c, e) = Inputs();
        c = c with { ShortCycling = c.ShortCycling with { Status = "attention", ReasonCode = "test", MaxStartsPerHour = 4 } };
        var r = PlantCheckAnalysis.Evaluate(0, 60, c, e, new(0, 0, 0, 0, 0, 0, null, null));
        Assert.Equal("compressor-short-runs", r.Findings[0].RuleId);
        Assert.Equal("attention", r.Findings[0].Status);
        Assert.Equal("notAssessable", r.Findings.Single(f => f.RuleId == "recorded-heater-use").Status);
    }

    [Fact]
    public void ObservedContinuousOperationCanBePositiveWithoutCompletedRuns()
    {
        var (c, e) = Inputs();
        var r = PlantCheckAnalysis.Evaluate(0, 60, c, e, new(60, 0, 0, 0, 0, 0, null, null), new(600, 0, 0, 600));
        var finding = r.Findings.Single(f => f.RuleId == "compressor-short-runs");
        Assert.Equal("normal", finding.Status); Assert.Equal("observedContinuousOperation", finding.ReasonCode);
        Assert.Equal(0, r.Cycling.EligibleRuns); Assert.True(r.Operation.SustainedOperation);
        Assert.Equal(0, finding.From); Assert.Equal(60, finding.To);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void ExistingWarningsAndShortRunsOverrideTheAdditionalPositiveEvidence(bool warning, int shortRuns)
    {
        var (c, e) = Inputs();
        c = c with { ShortCycling = c.ShortCycling with { Status = warning ? "attention" : "observedShortRuns", ShortRuns = shortRuns } };
        var r = PlantCheckAnalysis.Evaluate(0, 60, c, e, new(60, 0, 0, 0, 0, 0, null, null), new(600, 0, 0, 600));
        Assert.NotEqual("observedContinuousOperation", r.Findings.Single(f => f.RuleId == "compressor-short-runs").ReasonCode);
    }

    [Theory]
    [InlineData(0, 0, "notAssessable")]
    [InlineData(30, 0, "partial")]
    [InlineData(60, 0, "normal")]
    [InlineData(30, 30, "observed")]
    public void HeaterFindingsDistinguishObservedOffAndUnknown(long covered, long active, string expected)
    {
        var (c, e) = Inputs();
        var r = PlantCheckAnalysis.Evaluate(0, 60, c, e, new(covered, active, 0, 0, 0, 0, null, null));
        Assert.Equal(expected, r.Findings.Single(f => f.RuleId == "recorded-heater-use").Status);
    }

    [Fact]
    public void UnknownAuxiliaryEnergyAndDerivedRuntimeCannotLookFullyMeasured()
    {
        var (c, e) = Inputs();
        c = c with { DerivedRuntimeSeconds = 30, SystemOutageSeconds = 30 };
        e = e with { Combined = e.Combined! with { UnmeasuredAuxiliarySeconds = 30 } };
        var r = PlantCheckAnalysis.Evaluate(0, 60, c, e, new(60, 0, 0, 0, 0, 0, null, null));
        Assert.Equal("partial", r.Findings.Single(f => f.RuleId == "recorded-runtime-coverage").Status);
        Assert.Equal("partial", r.Findings.Single(f => f.RuleId == "recorded-energy-coverage").Status);
        Assert.Equal(30, r.Runtime.SystemOutageSeconds);
    }
}
