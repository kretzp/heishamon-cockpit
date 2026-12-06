using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class DefrostCyclingTests
{
    [Fact]
    public void DefrostRestartsRemainRealStartsButCannotTriggerCyclingWarnings()
    {
        var tracker = new CompressorRunTracker(0, 4000);
        tracker.Observe(F(0, false, false));
        for (var i = 0; i < 4; i++) {
            var start = 10 + i * 900;
            tracker.Observe(F(start, true, true));
            tracker.Observe(F(start + 30, true, false));
            tracker.Observe(F(start + 90, false, false));
        }
        var result = tracker.Finish();
        Assert.Equal(4, result.Starts); Assert.Equal(4, result.DefrostStarts);
        Assert.Equal(4, result.EligibleRuns); Assert.Equal(360, result.EligibleSeconds);
        Assert.Equal(360, result.RuntimeSeconds);
        Assert.Equal(0, result.ShortCycleEligibleRuns); Assert.Equal(4, result.ExcludedDefrostRuns);
        Assert.Equal(0, result.ShortRuns); Assert.Equal(0, result.CriticalRuns);
        Assert.Equal(0, result.AssessmentCriticalRuns); Assert.Equal(0, result.MaxStartsPerHour);
        Assert.False(result.Conspicuous);
        Assert.All(result.RecentRuns, run => {
            Assert.True(run.DefrostRelatedStart); Assert.Equal("mixed", run.Kind);
            Assert.False(run.Short); Assert.False(run.Critical);
        });
    }

    [Fact]
    public void GenuineHeatingStartRemainsAssessableEvenIfItsRunLaterDefrosts()
    {
        var tracker = new CompressorRunTracker(0, 1000);
        tracker.Observe(F(0, false, false)); tracker.Observe(F(30, true, false));
        tracker.Observe(F(60, true, true)); tracker.Observe(F(90, false, true));
        var result = tracker.Finish();
        Assert.Equal(1, result.HeatingStarts); Assert.Equal(0, result.DefrostStarts);
        Assert.Equal(1, result.ShortCycleEligibleRuns); Assert.Equal(1, result.ShortRuns);
        Assert.Equal(1, result.AssessmentCriticalRuns); Assert.Equal(1, result.MaxStartsPerHour);
        Assert.False(Assert.Single(result.RecentRuns).DefrostRelatedStart);
    }

    [Theory]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void MissingDefrostAtRestartUsesOnlyTheBoundedLastKnownState(int unknownSeconds, bool excluded)
    {
        var tracker = new CompressorRunTracker(0, 1000);
        tracker.Observe(F(0, false, true)); tracker.Observe(F(30, false, null));
        tracker.Observe(F(30 + unknownSeconds, true, null)); tracker.Observe(F(60 + unknownSeconds, false, false));
        var result = tracker.Finish();
        Assert.Equal(1, result.Starts); Assert.Equal(30, result.RuntimeSeconds);
        Assert.Equal(excluded ? 1 : 0, result.DefrostStarts);
        Assert.Equal(excluded ? 0 : 1, result.ShortCycleEligibleRuns);
        Assert.Equal(excluded, Assert.Single(result.RecentRuns).DefrostRelatedStart);
    }

    [Fact]
    public void ExplicitDefrostOffAtRestartCancelsTheExclusionImmediately()
    {
        var tracker = new CompressorRunTracker(0, 1000);
        tracker.Observe(F(0, false, true)); tracker.Observe(F(30, true, false)); tracker.Observe(F(60, false, false));
        var result = tracker.Finish();
        Assert.Equal(0, result.DefrostStarts); Assert.Equal(1, result.ShortCycleEligibleRuns);
        Assert.Equal(1, result.ShortRuns);
    }

    [Fact]
    public void GenuineStartsStillTriggerWarningsWhenDefrostStartsAreAlsoPresent()
    {
        var tracker = new CompressorRunTracker(0, 4000);
        tracker.Observe(F(0, false, false));
        for (var i = 0; i < 4; i++) {
            var at = i * 900 + 10;
            tracker.Observe(F(at, true, false)); tracker.Observe(F(at + 60, false, true));
            tracker.Observe(F(at + 90, true, true)); tracker.Observe(F(at + 120, false, false));
        }
        var result = tracker.Finish();
        Assert.Equal(8, result.Starts); Assert.Equal(4, result.DefrostStarts);
        Assert.Equal(4, result.ShortCycleEligibleRuns); Assert.Equal(4, result.ShortRuns);
        Assert.Equal(4, result.MaxStartsPerHour); Assert.Equal(4, result.AssessmentCriticalRuns);
        Assert.True(result.Conspicuous);
    }

    [Fact]
    public void DefrostRunsBeforeTheSelectedWindowAreAlsoExcludedFromRollingAssessment()
    {
        var tracker = new CompressorRunTracker(1000, 2000);
        tracker.Observe(F(0, false, false)); tracker.Observe(F(30, true, true)); tracker.Observe(F(60, false, false));
        tracker.Observe(F(1200, true, false)); tracker.Observe(F(1230, false, false));
        var result = tracker.Finish();
        Assert.Equal(1, result.AssessmentCriticalRuns); Assert.Equal(1, result.MaxStartsPerHour);
        Assert.Equal(1, result.Starts); Assert.Equal(0, result.DefrostStarts);
    }

    private static CycleObservation F(long time, bool? running, bool? defrost) => new(time, time + 30, running, defrost, 4, 0);
}
