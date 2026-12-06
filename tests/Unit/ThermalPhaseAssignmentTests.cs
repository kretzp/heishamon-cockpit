using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class ThermalPhaseAssignmentTests
{
    [Theory]
    [InlineData(5224d, 0d, "heating", "heatChannel")]
    [InlineData(0d, 5224d, "hotWater", "heatChannel")]
    [InlineData(50000d, 0d, "heating", "heatChannel")]
    [InlineData(50001d, 0d, "hotWater", "followingMode")]
    [InlineData(1000d, 1000d, "hotWater", "followingMode")]
    [InlineData(0d, 0d, "hotWater", "followingMode")]
    [InlineData(null, 1000d, "hotWater", "followingMode")]
    [InlineData(1000d, null, "hotWater", "followingMode")]
    [InlineData(-1d, 1000d, "hotWater", "followingMode")]
    [InlineData(double.NaN, 0d, "hotWater", "followingMode")]
    [InlineData(double.PositiveInfinity, 0d, "hotWater", "followingMode")]
    public void ShortUnclearTransitionUsesValidUnambiguousHeatFirst(double? heat, double? water, string expected, string basis)
    {
        var analysis = new CycleAnalysis(0, 90);
        analysis.Observe(Row(0, 0));
        analysis.Observe(Row(30, null) with { HeatingWatts = heat, HotWaterWatts = water });
        analysis.Observe(Row(60, 1));
        var result = analysis.Finish();
        var section = Assert.Single(result.Timeline, p => p.From == 30);
        Assert.Equal(expected, section.Phase);
        Assert.Equal(basis, section.AssignmentBasis);
        Assert.True(section.Derived);
        Assert.Equal(expected == "heating" ? 60 : 30, result.HeatingSeconds);
        Assert.Equal(expected == "hotWater" ? 60 : 30, result.HotWaterSeconds);
        Assert.Equal(90, result.RunSeconds);
    }

    [Fact]
    public void DifferentHeatHintsInsideOneBlockAreNotMerged()
    {
        var analysis = new CycleAnalysis(0, 120);
        analysis.Observe(Row(0, 0));
        analysis.Observe(Row(30, null) with { HeatingWatts = 5000, HotWaterWatts = 0 });
        analysis.Observe(Row(60, null) with { HeatingWatts = 0, HotWaterWatts = 6000 });
        analysis.Observe(Row(90, 1));
        var result = analysis.Finish();
        Assert.Equal(60, result.HeatingSeconds);
        Assert.Equal(60, result.HotWaterSeconds);
        Assert.Equal(30, result.DerivedHeatingSeconds);
        Assert.Equal(30, result.DerivedHotWaterSeconds);
    }

    [Fact]
    public void HeatHintsCannotSplitALongBlockIntoShortAssignableGaps()
    {
        var analysis = new CycleAnalysis(0, 390);
        analysis.Observe(Row(0, 0));
        for (var at = 30; at < 360; at += 30)
            analysis.Observe(Row(at, null) with { HeatingWatts = at % 60 == 0 ? 5000 : 0, HotWaterWatts = at % 60 == 0 ? 0 : 6000 });
        analysis.Observe(Row(360, 1));
        var result = analysis.Finish();
        Assert.Equal(330, result.SystemOutageSeconds);
        Assert.Equal(60, result.RunSeconds);
        Assert.DoesNotContain(result.Timeline, p => p.Derived);
    }

    [Fact]
    public void HeatHintsDoNotOverrideKnownModesOrDefrostTransitions()
    {
        var phases = new[] { new CyclePhase(0, 30, "defrost"), new CyclePhase(30, 60, "unknown", 0, 5000),
            new CyclePhase(60, 90, "heating", 0, 5000) };
        var assigned = CyclePhaseAssignment.Assign(phases);
        Assert.Equal("heating", assigned[1].Phase);
        Assert.Equal("heating", assigned[2].Phase);
        Assert.False(assigned[2].Derived);
    }

    private static CycleObservation Row(long time, int? valve) => new(time, time + 30, true, false, 4, valve);
}
