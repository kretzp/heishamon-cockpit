using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class CycleOutageTests
{
    [Theory]
    [InlineData(false, 300, 360, 0)]
    [InlineData(false, 301, 60, 301)]
    [InlineData(true, 300, 360, 0)]
    [InlineData(true, 301, 60, 301)]
    public void OnlyGapsStrictlyOverFiveMinutesAreRemoved(bool defrost, int gap, int runtime, int outage)
    {
        var analysis = new CycleAnalysis(0, gap + 60);
        analysis.Observe(Row(0, defrost));
        analysis.Observe(Row(gap + 30, defrost));
        var result = analysis.Finish();
        Assert.Equal(outage, result.SystemOutageSeconds);
        Assert.Equal(runtime, result.RunSeconds);
        Assert.Equal(defrost ? runtime : 0, result.DefrostSeconds);
        Assert.Equal(defrost ? runtime : 0, result.DefrostRunSeconds);
        Assert.Equal(defrost ? 0 : runtime, result.HeatingSeconds);
        Assert.Equal(outage == 0 ? gap : 0, result.EstimatedRuntimeSeconds);
        Assert.Equal(0, result.OtherRunSeconds);
        AssertSum(result);
    }

    [Fact]
    public void ExplicitUnknownCompressorBlockIsNotContinuedInRuntime()
    {
        var analysis = new CycleAnalysis(0, 390);
        analysis.Observe(Row(0, false));
        analysis.Observe(new(30, 360, null, null, null, null));
        analysis.Observe(Row(360, false));
        var result = analysis.Finish();
        Assert.Equal(330, result.SystemOutageSeconds);
        Assert.Equal(60, result.RunSeconds);
        AssertSum(result);
    }

    [Theory]
    [InlineData(300, 360, 0)]
    [InlineData(330, 60, 330)]
    public void ActiveDefrostDoesNotHideMissingCompressorData(int gap, int runtime, int outage)
    {
        var analysis = new CycleAnalysis(0, gap + 60);
        analysis.Observe(Row(0, true));
        analysis.Observe(new(30, gap + 30, null, true, 0, 0));
        analysis.Observe(Row(gap + 30, true));
        var result = analysis.Finish();
        Assert.Equal(outage, result.SystemOutageSeconds);
        Assert.Equal(runtime, result.RunSeconds);
        Assert.Equal(runtime, result.DefrostRunSeconds);
        Assert.Equal(runtime, result.DefrostSeconds);
        Assert.Equal(outage == 0 ? gap : 0, result.DerivedDefrostSeconds);
        AssertSum(result);
    }

    [Fact]
    public void ShortRecordedDefrostDuringCompressorGapIsNotReassignedToHeating()
    {
        var analysis = new CycleAnalysis(0, 90);
        analysis.Observe(Row(0, false));
        analysis.Observe(new(30, 60, null, true, 0, 0));
        analysis.Observe(Row(60, false));
        var result = analysis.Finish();
        Assert.Equal(90, result.RunSeconds);
        Assert.Equal(60, result.HeatingSeconds);
        Assert.Equal(30, result.DefrostRunSeconds);
        Assert.Equal(30, result.DefrostSeconds);
        Assert.Equal(30, result.DerivedDefrostSeconds);
        Assert.Contains(result.Timeline, row => row is { Phase: "defrost", Derived: true, AssignmentBasis: "recordedDefrost" });
        AssertSum(result);
    }

    [Fact]
    public void LongActivityUnknownIsExcludedEvenWithKnownRunningState()
    {
        var analysis = new CycleAnalysis(0, 390);
        analysis.Observe(Row(0, true));
        analysis.Observe(new(30, 360, true, false, null, null));
        analysis.Observe(Row(360, true));
        var result = analysis.Finish();
        Assert.Equal(330, result.SystemOutageSeconds);
        Assert.Equal(60, result.RunSeconds);
        Assert.Equal(60, result.DefrostSeconds);
        Assert.Equal(0, result.UnknownOperatingSeconds);
        Assert.Equal(0, result.OtherRunSeconds);
        AssertSum(result);
    }

    [Fact]
    public void TrailingOutageIsRemovedWithoutARecoverySample()
    {
        var analysis = new CycleAnalysis(0, 1000);
        analysis.Observe(Row(0, true));
        var result = analysis.Finish();
        Assert.Equal(970, result.SystemOutageSeconds);
        Assert.Equal(30, result.RunSeconds);
        Assert.Equal(30, result.DefrostSeconds);
        AssertSum(result);
    }

    [Fact]
    public void ShortWindowInsideALongOutageStillExcludesItsEntireOverlap()
    {
        var analysis = new CycleAnalysis(600, 660);
        analysis.Observe(Row(0, false));
        var result = analysis.Finish();
        Assert.Equal(60, result.SystemOutageSeconds);
        Assert.Equal(0, result.RunSeconds);
        Assert.Single(result.Timeline, p => p.Phase == "outage");
    }

    [Fact]
    public void LeadingMissingHistoryDoesNotInventRuntime()
    {
        var analysis = new CycleAnalysis(0, 390);
        analysis.Observe(Row(360, false));
        var result = analysis.Finish();
        Assert.Equal(360, result.SystemOutageSeconds);
        Assert.Equal(30, result.RunSeconds);
        AssertSum(result);
    }

    [Fact]
    public void KnownDefrostOffDuringMissingCompressorMustNotSubtractNonexistentDefrost()
    {
        var analysis = new CycleAnalysis(0, 390);
        analysis.Observe(Row(0, true));
        analysis.Observe(new(30, 360, null, false, 0, 0));
        analysis.Observe(Row(360, false));
        var result = analysis.Finish();
        Assert.Equal(330, result.SystemOutageSeconds);
        Assert.Equal(30, result.DefrostSeconds);
        Assert.Equal(60, result.RunSeconds);
        AssertSum(result);
    }

    [Fact]
    public void ExplicitUnknownContextBeforeShortWindowStillMarksOutage()
    {
        var analysis = new CycleAnalysis(600, 660);
        analysis.Observe(Row(0, false));
        for (var at = 30; at < 900; at += 30)
            analysis.Observe(new(at, at + 30, true, false, null, null));
        analysis.Observe(Row(900, false));
        var result = analysis.Finish();
        Assert.Equal(60, result.SystemOutageSeconds);
        Assert.Equal(0, result.RunSeconds);
        Assert.Equal(0, result.OtherRunSeconds);
        AssertSum(result);
    }

    [Fact]
    public void HistoricalWindowAtBeginningOfOutageUsesLookahead()
    {
        var analysis = new CycleAnalysis(0, 60);
        analysis.Observe(Row(0, false));
        var result = analysis.Finish(390);
        Assert.Equal(30, result.SystemOutageSeconds);
        Assert.Equal(30, result.RunSeconds);
        AssertSum(result);
    }

    [Fact]
    public void HeldGapWithoutAssignableModeIsDerivedOtherOnlyOnce()
    {
        var analysis = new CycleAnalysis(0, 90);
        analysis.Observe(Row(0, false));
        analysis.Observe(new(60, 90, false, false, 0, 0));
        var result = analysis.Finish();
        Assert.Equal(60, result.RunSeconds);
        Assert.Equal(30, result.MeasuredRuntimeSeconds);
        Assert.Equal(30, result.DerivedRuntimeSeconds);
        Assert.Equal(30, result.DerivedOtherSeconds);
        Assert.Equal(30, result.OtherRunSeconds);
        AssertSum(result);
    }

    private static CycleObservation Row(long at, bool defrost) => new(at, at + 30, true, defrost, 0, 0);
    private static void AssertSum(CycleResult result)
    {
        Assert.Equal(result.RunSeconds, result.HeatingSeconds + result.HotWaterSeconds + result.CoolingSeconds + result.DefrostRunSeconds + result.OtherRunSeconds);
        Assert.Equal(result.RunSeconds, result.MeasuredRuntimeSeconds + result.DerivedRuntimeSeconds);
        Assert.True(result.MeasuredRuntimeSeconds >= 0);
        Assert.True(result.DerivedOtherSeconds >= 0);
        Assert.Equal(result.DerivedRuntimeSeconds, result.DerivedHeatingSeconds + result.DerivedHotWaterSeconds + result.DerivedCoolingSeconds + result.DerivedDefrostSeconds + result.DerivedOtherSeconds);
    }
}
