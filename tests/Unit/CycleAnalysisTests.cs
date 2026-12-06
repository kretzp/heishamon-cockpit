using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class CycleAnalysisTests
{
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
    public void GapDoesNotInventEdgesOrACompleteRun()
    {
        var result = Analyze(F(0, false), F(30, true), F(60, true, true),
            F(120, true, true), F(150, true), F(180, false));
        Assert.Equal(1, result.Starts);
        Assert.Equal(1, result.Defrosts);
        Assert.Equal(0, result.CompleteRuns);
        Assert.Equal(60, result.UnknownCompressorSeconds);
        Assert.Contains(result.Timeline, row => row.Phase == "gap" && row.From == 60 && row.To == 120);
        Assert.Null(result.ShortestPauseSeconds);
    }

    [Fact]
    public void MissingDefrostDoesNotHideAKnownCompressorStartOrInventAMode()
    {
        var result = Analyze(F(0, false), F(30, true, null), F(60, true), F(90, false));
        Assert.Equal(1, result.Starts);
        Assert.Equal(1, result.OtherStarts);
        Assert.Equal(60, result.RunSeconds);
        Assert.Equal(30, result.OtherRunSeconds);
        Assert.Equal(0, result.Defrosts);
        Assert.Equal(60, result.UnknownDefrostSeconds);
    }

    [Fact]
    public void DefrostRemainsVisibleWhenCompressorSamplesAreMissing()
    {
        var result = Analyze(F(0, null), F(30, null, true), F(60, null));
        Assert.Equal(1, result.Defrosts);
        Assert.Equal(30, result.DefrostSeconds);
        Assert.Equal(60, result.UnknownCompressorSeconds);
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

    private static CycleObservation F(int time, bool? running, bool? defrost = false, int valve = 0)
        => new(time, time + 30, running, defrost, 4, valve);

    private static CycleResult Analyze(params CycleObservation[] frames)
    {
        var analysis = new CycleAnalysis(0, frames[^1].Time);
        foreach (var frame in frames) analysis.Observe(frame);
        return analysis.Finish();
    }
}
