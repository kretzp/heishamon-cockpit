using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class WaermewachtCyclingTests
{
    [Theory]
    [InlineData(299, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void GapToleranceMatchesUpstreamStrictBoundary(int gap, bool eligible)
    {
        var tracker = new CompressorRunTracker(0, 1000);
        tracker.Observe(F(0, false)); tracker.Observe(F(30, true)); tracker.Observe(F(60, null));
        tracker.Observe(F(60 + gap, true)); tracker.Observe(F(90 + gap, false));
        var result = tracker.Finish();
        Assert.Equal(1, result.Starts);
        Assert.Equal(eligible ? 1 : 0, result.EligibleRuns);
        Assert.Equal(!eligible, Assert.Single(result.RecentRuns).Uncertain);
        Assert.Equal(gap + 60, result.RuntimeSeconds);
    }

    [Fact]
    public void LongGapAfterOffStillCountsAStartButNotAnEligibleRun()
    {
        var tracker = new CompressorRunTracker(0, 1000);
        foreach (var frame in new[] { F(0, false), F(30, null), F(331, true), F(361, false) }) tracker.Observe(frame);
        var result = tracker.Finish();
        Assert.Equal(1, result.Starts); Assert.Equal(0, result.EligibleRuns);
        Assert.True(Assert.Single(result.RecentRuns).Counted);
        Assert.True(result.RecentRuns[0].Uncertain);
    }

    [Fact]
    public void FirstSeenOnIsNotACountedStartOrAShortRun()
    {
        var tracker = new CompressorRunTracker(0, 1000);
        tracker.Observe(F(0, true)); tracker.Observe(F(30, false));
        var result = tracker.Finish();
        Assert.Equal(0, result.Starts); Assert.Equal(0, result.EligibleRuns);
        Assert.Equal(30, result.RuntimeSeconds); Assert.False(Assert.Single(result.RecentRuns).Counted);
    }

    [Theory]
    [InlineData(359, true, true)]
    [InlineData(360, true, false)]
    [InlineData(599, true, false)]
    [InlineData(600, false, false)]
    public void ShortAndCriticalUseAllModesAndStrictDurationBoundaries(int seconds, bool shortRun, bool critical)
    {
        var tracker = new CompressorRunTracker(0, 1000);
        tracker.Observe(F(0, false)); tracker.Observe(F(1, true) with { Valve = 1 });
        tracker.Observe(F(100, true) with { Defrost = true }); tracker.Observe(F(seconds + 1, false));
        var result = tracker.Finish();
        Assert.Equal(1, result.EligibleRuns);
        Assert.Equal(shortRun ? 1 : 0, result.ShortRuns);
        Assert.Equal(critical ? 1 : 0, result.CriticalRuns);
    }

    [Fact]
    public void FinishedRunsAreSelectedByEndAndUpperBoundaryIsExclusive()
    {
        var tracker = new CompressorRunTracker(100, 500);
        foreach (var frame in new[] { F(0, false), F(30, true), F(150, false), F(200, true), F(500, false) }) tracker.Observe(frame);
        var result = tracker.Finish();
        Assert.Equal(1, result.Starts); Assert.Equal(1, result.EligibleRuns);
        Assert.Equal(120, result.EligibleSeconds);
        Assert.Equal(350, result.RuntimeSeconds);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void WarningNeedsMoreThanThreeStartsInARollingHour(int starts, bool warning)
    {
        var tracker = new CompressorRunTracker(0, 4000);
        tracker.Observe(F(0, false));
        for (var i = 0; i < starts; i++) { tracker.Observe(F(1 + i * 900, true)); tracker.Observe(F(601 + i * 900, false)); }
        var result = tracker.Finish();
        Assert.Equal(starts, result.MaxStartsPerHour); Assert.Equal(warning, result.Conspicuous);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void WarningNeedsAtLeastThreeCriticalRunsIn24Hours(int count, bool warning)
    {
        var tracker = new CompressorRunTracker(0, 20000);
        tracker.Observe(F(0, false));
        for (var i = 0; i < count; i++) { tracker.Observe(F(1 + i * 4000, true)); tracker.Observe(F(101 + i * 4000, false)); }
        Assert.Equal(warning, tracker.Finish().Conspicuous);
    }

    private static CycleObservation F(long time, bool? running) => new(time, time + 30, running, false, 4, 0);
}
