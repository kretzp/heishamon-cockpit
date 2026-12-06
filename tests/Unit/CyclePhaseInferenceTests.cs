using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class CyclePhaseInferenceTests
{
    [Theory]
    [InlineData("heating", "heating", "heating")]
    [InlineData("hotWater", "hotWater", "hotWater")]
    [InlineData("cooling", "cooling", "cooling")]
    [InlineData("defrost", "defrost", "defrost")]
    [InlineData("defrost", "heating", "heating")]
    [InlineData("heating", "defrost", "heating")]
    [InlineData("defrost", "hotWater", "hotWater")]
    [InlineData("cooling", "defrost", "cooling")]
    [InlineData("heating", "hotWater", "hotWater")]
    [InlineData("hotWater", "heating", "heating")]
    [InlineData("cooling", "heating", "heating")]
    [InlineData("off", "heating", null)]
    public void AssignsOnlySupportedNeighbors(string left, string right, string? expected)
    {
        var result = Analyze(left, right, 300);
        var middle = result.Timeline.Where(p => p.From >= 30 && p.To <= 330).ToArray();
        Assert.Equal(2, middle.Length);
        Assert.All(middle, p => Assert.Equal(expected is not null, p.Derived));
        if (expected is not null) Assert.All(middle, p => Assert.Equal(expected, p.Phase));
        Assert.Equal(270, result.UnknownCompressorSeconds);
        Assert.Equal(expected is null ? 30 : 0, result.UnknownOperatingSeconds);
        var derivedTotal = result.DerivedHeatingSeconds + result.DerivedHotWaterSeconds + result.DerivedCoolingSeconds + result.DerivedDefrostSeconds;
        Assert.Equal(expected is null ? 0 : 300, derivedTotal);
        Assert.Equal(result.RunSeconds, result.MeasuredRuntimeSeconds + result.DerivedRuntimeSeconds);
        Assert.Equal(result.DerivedRuntimeSeconds, result.DerivedHeatingSeconds + result.DerivedHotWaterSeconds + result.DerivedCoolingSeconds + result.DerivedDefrostSeconds + result.DerivedOtherSeconds);
        Assert.Equal(result.RunSeconds, result.HeatingSeconds + result.HotWaterSeconds + result.CoolingSeconds + result.DefrostRunSeconds + result.OtherRunSeconds);
        if (expected is not null) Assert.Equal(0, result.OtherRunSeconds);
        if (expected == "defrost") Assert.Equal(360, result.DefrostSeconds);
        if (expected is not null && expected != "defrost") Assert.Equal(left == "defrost" || right == "defrost" ? 30 : 0, result.DefrostSeconds);
        Assert.Equal("unknown", middle[0].OriginalPhase ?? middle[0].Phase);
        Assert.Equal("gap", middle[1].OriginalPhase ?? middle[1].Phase);
    }

    [Fact]
    public void CombinedGapOverFiveMinutesRemainsUnassigned()
    {
        var result = Analyze("heating", "heating", 301);
        Assert.DoesNotContain(result.Timeline, p => p.Derived);
        Assert.Equal(301, result.SystemOutageSeconds);
        Assert.Equal(60, result.RunSeconds);
        Assert.Equal(60, result.HeatingSeconds);
        Assert.Equal(0, result.OtherRunSeconds);
        Assert.Equal(0, result.EstimatedRuntimeSeconds);
        Assert.Single(result.Timeline, p => p.Phase == "outage");
    }

    [Fact]
    public void UnboundedGapRemainsUnassigned()
    {
        var analysis = new CycleAnalysis(0, 120);
        analysis.Observe(Row(30, "heating"));
        Assert.DoesNotContain(analysis.Finish().Timeline, p => p.Derived);
    }

    [Theory]
    [InlineData("heating", 30)]
    [InlineData("defrost", 90)]
    public void PureGapReassignsHeldDefrostWithoutDoubleCounting(string right, long expectedDefrost)
    {
        var analysis = new CycleAnalysis(0, 90);
        analysis.Observe(Row(0, "defrost"));
        analysis.Observe(Row(60, right));
        var result = analysis.Finish();
        Assert.Equal(expectedDefrost, result.DefrostSeconds);
        Assert.Equal(90, result.RunSeconds);
        Assert.Equal(30, result.DerivedHeatingSeconds + result.DerivedDefrostSeconds);
        Assert.Equal(0, result.OtherRunSeconds);
    }

    [Fact]
    public void InferenceTotalsIncludeSectionsBeyondDisplayLimit()
    {
        var analysis = new CycleAnalysis(0, 90000);
        for (var i = 0; i < 3000; i++)
            analysis.Observe(i % 3 == 1 ? new(i * 30, (i + 1) * 30, true, false, null, null)
                : Row(i * 30, i % 3 == 0 ? "heating" : "defrost"));
        var result = analysis.Finish();
        Assert.True(result.TimelineTruncated);
        Assert.Equal(2000, result.Timeline.Count);
        Assert.Equal(30000, result.DerivedHeatingSeconds);
        Assert.Equal(90000, result.RunSeconds);
        Assert.Equal(90000, result.HeatingSeconds + result.DefrostRunSeconds);
    }

    private static CycleResult Analyze(string left, string right, int gap)
    {
        var analysis = new CycleAnalysis(0, gap + 60);
        analysis.Observe(Row(0, left));
        analysis.Observe(new(30, 60, true, false, null, null));
        analysis.Observe(Row(30 + gap, right));
        return analysis.Finish();
    }

    private static CycleObservation Row(long time, string phase) => new(time, time + 30,
        phase != "off", phase == "defrost", phase == "cooling" ? 1 : 0, phase == "hotWater" ? 1 : 0);
}
