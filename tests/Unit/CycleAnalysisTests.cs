using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class CycleAnalysisTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(7)]
    public void RoomValveInCoolingModeIsCooling(int mode)
    {
        var result = Analyze(F(0, false), F(30, true) with { Mode = mode },
            F(60, true) with { Mode = mode }, F(90, false));
        Assert.Equal(1, result.CoolingStarts);
        Assert.Equal(60, result.CoolingSeconds);
        Assert.Equal("cooling", Assert.Single(result.RecentRuns).Kind);
        Assert.Equal(0, result.OtherRunSeconds);
        Assert.Equal(1, result.ShortCycling.EligibleRuns);
    }

    [Fact]
    public void UnknownSectionDoesNotRelabelTheKnownPartsOfACompleteRun()
    {
        var result = Analyze(F(0, false), F(30, true), F(60, true) with { Valve = null },
            F(90, true), F(120, false));
        var run = Assert.Single(result.RecentRuns);
        Assert.Equal("heating", run.Kind);
        Assert.Equal(30, run.UnknownSeconds);
        Assert.Equal(60, run.HeatingSeconds);
        Assert.Equal(1, result.ShortCycling.EligibleRuns);
        Assert.Equal(0, result.UnknownOperatingSeconds);
        Assert.Contains(result.Timeline, row => row is { Phase: "heating", Derived: true, OriginalPhase: "unknown", From: 60, To: 90 });
        Assert.Contains(result.Timeline, row => row is { Phase: "heating", From: 30, To: 60 });
    }

    [Fact]
    public void TankValveIsHotWaterEvenWithMissingSetMode()
    {
        var result = Analyze(F(0, false), F(30, true, valve: 1) with { Mode = null }, F(60, false));
        Assert.Equal(1, result.HotWaterStarts);
        Assert.Equal("hotWater", Assert.Single(result.RecentRuns).Kind);
    }
    [Fact]
    public void DefrostAndHotWaterDoNotSplitAContinuousRun()
    {
        var result = Analyze(
            F(0, false), F(30, true), F(60, true, valve: 1), F(90, true, true),
            F(120, true), F(150, false));
        Assert.Equal(1, result.Starts);
        Assert.Equal(1, result.HeatingStarts);
        Assert.Equal(0, result.HotWaterStarts);
        Assert.Equal(1, result.CompleteRuns);
        Assert.Equal(1, result.Defrosts);
        Assert.Equal(120, result.RunSeconds);
        Assert.Equal(60, result.HeatingSeconds);
        Assert.Equal(30, result.HotWaterSeconds);
        Assert.Equal(30, result.DefrostRunSeconds);
        Assert.Equal(30, result.DefrostSeconds);
    }

    [Fact]
    public void RestartDuringDefrostCountsOnlyAsADefrostStartOfTheCompressor()
    {
        var result = Analyze(F(0, false), F(30, true), F(60, false, true),
            F(90, true, true), F(120, true), F(150, false));
        Assert.Equal(2, result.Starts);
        Assert.Equal(1, result.HeatingStarts);
        Assert.Equal(1, result.DefrostStarts);
        Assert.Equal(1, result.Defrosts);
        Assert.Equal(60, result.DefrostSeconds);
        Assert.Equal(30, result.DefrostRunSeconds);
        Assert.Equal(30, result.ShortestPauseSeconds);
    }

    [Fact]
    public void FortyMinutesOfCompressorRuntimeIncludesEightMinutesOfDefrost()
    {
        var frames = Enumerable.Range(0, 82)
            .Select(i => F(i * 30, i is >= 1 and <= 80, i is >= 25 and < 41)).ToArray();
        var result = Analyze(frames);
        Assert.Equal(2400, result.RunSeconds);
        Assert.Equal(1920, result.HeatingSeconds);
        Assert.Equal(480, result.DefrostRunSeconds);
        Assert.Equal(480, result.DefrostSeconds);
        Assert.Equal(1, result.Starts);
    }

    [Fact]
    public void ShortGapKeepsTheRunWithoutInventingAnotherStart()
    {
        var result = Analyze(F(0, false), F(30, true), F(60, true, true),
            F(120, true, true), F(150, true), F(180, false));
        Assert.Equal(1, result.Starts);
        Assert.Equal(1, result.Defrosts);
        Assert.Equal(1, result.CompleteRuns);
        Assert.Equal(30, result.UnknownCompressorSeconds);
        Assert.Contains(result.Timeline, row => row.Phase == "defrost" && row.Derived && row.OriginalPhase == "gap" && row.From == 90 && row.To == 120);
        Assert.Null(result.ShortestPauseSeconds);
    }

    [Fact]
    public void MissingDefrostIsReportedOnlyForItsOwnInterval()
    {
        var result = Analyze(F(0, false), F(30, true, null), F(60, true), F(90, false));
        Assert.Equal(1, result.Starts);
        Assert.Equal(0, result.OtherStarts);
        Assert.Equal(1, result.HeatingStarts);
        Assert.Equal(60, result.RunSeconds);
        Assert.Equal(0, result.OtherRunSeconds);
        Assert.Equal(60, result.HeatingSeconds);
        Assert.Equal(0, result.UnknownOperatingSeconds);
        Assert.Equal(30, Assert.Single(result.RecentRuns).UnknownDefrostSeconds);
        Assert.Equal(1, result.ShortCycling.EligibleRuns);
        Assert.Equal(0, result.Defrosts);
        Assert.Equal(30, result.UnknownDefrostSeconds);
    }

    [Fact]
    public void DefrostRemainsVisibleWhenCompressorSamplesAreMissing()
    {
        var result = Analyze(F(0, null), F(30, null, true), F(60, null));
        Assert.Equal(1, result.Defrosts);
        Assert.Equal(30, result.DefrostSeconds);
        Assert.Equal(61, result.UnknownCompressorSeconds);
        Assert.Equal(0, result.DefrostRunSeconds);
        Assert.Contains(result.Timeline, row => row is { Phase: "defrost", From: 30, To: 60 });
    }

    [Fact]
    public void WindowUsesPreviousSampleWithoutCountingOutsideEdges()
    {
        var analysis = new CycleAnalysis(30, 75);
        foreach (var frame in new[] { F(0, true, true), F(30, true, true), F(60, true), F(90, false) })
            analysis.Observe(frame);
        var result = analysis.Finish();
        Assert.Equal(0, result.Starts);
        Assert.Equal(0, result.Defrosts);
        Assert.Equal(45, result.RunSeconds);
        Assert.Equal(30, result.DefrostSeconds);
    }

    [Theory]
    [InlineData(9, 1)]
    [InlineData(10, 0)]
    [InlineData(11, 0)]
    public void ShortRunsUseStrictThresholdAndObservedEdges(int minutes, int shortRuns)
    {
        var stop = 30 + minutes * 60;
        var frames = Enumerable.Range(0, stop / 30 + 1).Select(i => F(i * 30, i > 0 && i * 30 < stop)).ToArray();
        var result = Analyze(frames);
        Assert.Equal(1, result.ShortCycling.EligibleRuns);
        Assert.Equal(shortRuns, result.ShortCycling.ShortRuns);
        Assert.Equal(600, result.ShortCycling.MinimumRunSeconds);
        Assert.Equal(minutes * 60, result.CompleteRunSeconds);
        Assert.Equal(minutes * 60, result.ShortestRunSeconds);
        Assert.Equal(minutes * 60, result.LongestRunSeconds);
        var run = Assert.Single(result.RecentRuns);
        Assert.Equal(30, run.From);
        Assert.Equal(stop, run.To);
        Assert.Equal("heating", run.Kind);
        Assert.Equal(shortRuns > 0 ? "observedShortRuns" : "noShortRuns", result.ShortCycling.Status);
    }

    [Theory]
    [InlineData("hotWater")]
    [InlineData("mixed")]
    [InlineData("unknown")]
    [InlineData("defrost")]
    public void RunDurationsRemainWholeWhileDefrostStartsAreExcludedFromShortFinding(string kind)
    {
        var first = kind is "unknown" ? F(30, true) with { Valve = null } : kind is "hotWater" ? F(30, true, valve: 1) : kind is "defrost" ? F(30, true, true) : F(30, true);
        var middle = kind switch {
            "hotWater" or "mixed" => F(60, true, valve: 1),
            "defrost" => F(60, true, true),
            _ => F(60, true) with { Valve = null }
        };
        var result = Analyze(F(0, false), first, middle, F(90, false));
        Assert.Equal(1, result.CompleteRuns);
        Assert.Equal(60, result.CompleteRunSeconds);
        Assert.Equal(kind, Assert.Single(result.RecentRuns).Kind);
        Assert.Equal(kind == "defrost" ? 0 : 1, result.ShortCycling.EligibleRuns);
        Assert.Equal(kind == "defrost" ? 0 : 1, result.ShortCycling.ShortRuns);
        Assert.Equal(kind == "defrost" ? 1 : 0, result.ShortCycling.ExcludedDefrostRuns);
        Assert.Equal(kind == "defrost" ? "notAssessable" : kind == "unknown" ? "partialData" : "observedShortRuns", result.ShortCycling.Status);
    }

    [Fact]
    public void UncountedAndOpenRunsDoNotEnterShortStatisticsButShortGapsDo()
    {
        var firstSeen = Analyze(F(0, true), F(30, true), F(60, false));
        Assert.Equal(0, firstSeen.ShortCycling.EligibleRuns);
        Assert.False(Assert.Single(firstSeen.RecentRuns).Counted);
        var open = Analyze(F(0, false), F(30, true), F(60, true));
        Assert.Equal(0, open.ShortCycling.EligibleRuns);
        Assert.Empty(open.RecentRuns);
        var gap = Analyze(F(0, false), F(30, true), F(90, true), F(120, false));
        Assert.Equal(1, gap.ShortCycling.EligibleRuns);
        Assert.False(Assert.Single(gap.RecentRuns).Uncertain);
        var analysis = new CycleAnalysis(0, 60);
        foreach (var frame in new[] { F(0, false), F(30, true), F(60, true), F(90, false) }) analysis.Observe(frame);
        Assert.Equal(0, analysis.Finish().ShortCycling.EligibleRuns);
    }

    [Fact]
    public void SamplingPeriodTransitionsUseActualDurationAndCustomThreshold()
    {
        var analysis = new CycleAnalysis(0, 151, 120);
        foreach (var frame in new[] { F(0, false), F(30, true) with { ExpectedNext = 90 },
            F(90, true) with { ExpectedNext = 150 }, F(150, false) }) analysis.Observe(frame);
        var result = analysis.Finish();
        Assert.Equal(120, result.CompleteRunSeconds);
        Assert.Equal(1, result.ShortCycling.EligibleRuns);
        Assert.Equal(0, result.ShortCycling.ShortRuns);
        Assert.Equal(151, result.ShortCycling.CoveredSeconds);
    }

    [Fact]
    public void MissingCoveragePreventsReassuringFindingButPreservesPositiveEvidence()
    {
        var frames = Enumerable.Range(0, 24).Select(i => F(i * 30, i is >= 1 and <= 20)).ToArray();
        var analysis = new CycleAnalysis(0, 780);
        foreach (var frame in frames) analysis.Observe(frame);
        var result = analysis.Finish();
        Assert.Equal(1, result.ShortCycling.EligibleRuns);
        Assert.Equal("partialData", result.ShortCycling.Status);
        Assert.Equal(720, result.ShortCycling.CoveredSeconds);
        Assert.Equal(780, result.ShortCycling.ExpectedSeconds);
    }

    [Fact]
    public void PositiveFindingStillIdentifiesAnOpenRunWithFullDurationCoverage()
    {
        var result = Analyze(F(0, false), F(30, true), F(60, false), F(90, true), F(120, true));
        Assert.Equal(1, result.ShortCycling.ShortRuns);
        Assert.Equal("partialData", result.ShortCycling.Status);
        Assert.True(result.ShortCycling.HasIncompleteRuns);
        Assert.Equal(result.ShortCycling.ExpectedSeconds, result.ShortCycling.CoveredSeconds);
        Assert.Single(result.RecentRuns);
    }

    [Fact]
    public void RecentRunsAreBoundedWithoutLosingCounts()
    {
        var result = Analyze(Enumerable.Range(0, 123).Select(i => F(i * 30, i % 2 == 1)).ToArray());
        Assert.Equal(61, result.CompleteRuns);
        Assert.Equal(61, result.ShortCycling.ShortRuns);
        Assert.Equal(50, result.RecentRuns.Count);
        Assert.Equal(690, result.RecentRuns[0].From);
    }

    private static CycleObservation F(int time, bool? running, bool? defrost = false, int valve = 0)
        => new(time, time + 30, running, defrost, 4, valve);

    private static CycleResult Analyze(params CycleObservation[] frames)
    {
        var analysis = new CycleAnalysis(0, frames[^1].Time + 1);
        foreach (var frame in frames) analysis.Observe(frame);
        return analysis.Finish();
    }
}
