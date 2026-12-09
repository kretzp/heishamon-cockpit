using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class PeriodEfficiencyTests
{
    [Fact]
    public void ExhaustedSourceBudgetFailsRatherThanReturningTruncatedSuccess()
    {
        var analysis = new PeriodEfficiencyAnalysis(0, 200000, 0);
        Assert.Throws<EfficiencyResourceLimitException>(() => {
            for (var n = 0; n <= 4097; n++) analysis.Observe(F(n * 30) with { Generation = n.ToString() });
        });
    }

    [Fact]
    public void MoreThan64SourcesRetainEveryOriginalIntervalWithoutBlending()
    {
        var analysis = new PeriodEfficiencyAnalysis(0, 6000, 0);
        for (var i = 0; i <= 200; i++) analysis.Observe(F(i * 30) with { Generation = i.ToString() });
        var result = analysis.Finish();
        Assert.Equal(200, result.Sources.Count);
        Assert.Equal(6000, result.ValidSeconds);
        Assert.Equal(1000d * 6000 / 3600000, result.Modes[0].ElectricalKwh!.Value, 10);
        Assert.Null(result.Modes[0].PerformanceFactor);
        Assert.Empty(result.Exclusions);
    }

    [Fact]
    public void CoolingStandbyEntersCombinedButCoolingRuntimeDoesNot()
    {
        var result = Analyze(F(0, 1000, 3000), F(30, 50, 0) with { Phase = "cooling", Running = false },
            F(60, 1000, 0) with { Phase = "cooling" }, F(90));
        Assert.Equal(3, result.Modes[0].PerformanceFactor);
        Assert.Equal(3000d / 1050, result.Combined!.PerformanceFactor!.Value, 10);
        Assert.Equal(50d / 120000, result.Combined.StandbyElectricalKwh!.Value, 10);
    }
    [Fact]
    public void WaermewachtModeRatioIncludesAuxiliaryButOnlyCombinedRatioIncludesStandby()
    {
        var result = Analyze(F(0, 1000, 3000) with { AuxiliaryWatts = 500, IsDefrost = true },
            F(30, 50, 0) with { Running = false }, F(60, 50, 0) with { Running = false });
        var heat = result.Modes[0];
        Assert.Equal(2, heat.PerformanceFactor);
        Assert.Equal(3000d / 1550, result.Combined!.PerformanceFactor!.Value, 10);
        Assert.Equal(50d / 120000, heat.StandbyElectricalKwh!.Value, 10);
        Assert.Equal(500d / 120000, heat.AuxiliaryElectricalKwh!.Value, 10);
        Assert.Equal(1500d / 120000, heat.DefrostElectricalKwh!.Value, 10);
    }

    [Theory]
    [InlineData(0.499, false)]
    [InlineData(0.5, true)]
    public void MinimumPeriodEnergyMatchesWaermewacht(double kwh, bool assessable)
    {
        var analysis = new PeriodEfficiencyAnalysis(0, 3600);
        analysis.Observe(F(0, kwh * 1000, 3000) with { ExpectedNext = 3600 });
        analysis.Observe(F(3600, kwh * 1000, 3000));
        var result = analysis.Finish();
        Assert.Equal(kwh, result.Modes[0].ElectricalKwh!.Value, 10);
        Assert.Equal(assessable, result.Modes[0].PerformanceFactor.HasValue);
    }

    [Fact]
    public void MeasuredZeroElectricityIsKeptWithoutInventingARatio()
    {
        var result = Analyze(F(0, 0, 0), F(30, 0, 0));
        Assert.Equal(30, result.ValidSeconds);
        Assert.Equal(0, result.Modes[0].ElectricalKwh);
        Assert.Equal(0, result.Modes[0].ThermalKwh);
        Assert.Null(result.Modes[0].PerformanceFactor);
    }
    [Fact]
    public void PeriodRatioUsesEnergySumsRatherThanAverageCop()
    {
        var result = Analyze(F(0, 1000, 3000), F(30, 6000, 12000), F(60, 6000, 12000));
        var heat = result.Modes.Single(m => m.Mode == "heat");
        Assert.Equal(15d / 7, heat.PerformanceFactor!.Value, 10);
        Assert.Equal(7d / 120, heat.ElectricalKwh!.Value, 10);
        Assert.Equal(15d / 120, heat.ThermalKwh!.Value, 10);
        Assert.Equal(60, heat.ValidSeconds);
        Assert.Null(result.Modes.Single(m => m.Mode == "dhw").PerformanceFactor);
    }

    [Fact]
    public void HeatingAndHotWaterKeepSeparateEnergiesAndExcludeModeBoundary()
    {
        var result = Analyze(F(0), F(30), F(60) with { Phase = "dhw", ThermalWatts = 2000 },
            F(90) with { Phase = "dhw", ThermalWatts = 2000 });
        Assert.Equal(4, result.Modes[0].PerformanceFactor);
        Assert.Equal(2, result.Modes[1].PerformanceFactor);
        Assert.Equal(60, result.Modes[0].ValidSeconds);
        Assert.Equal(90, result.ValidSeconds);
    }

    [Fact]
    public void SourceChangesNeverProduceABlendedRatio()
    {
        var result = Analyze(F(0), F(30), F(60) with { ElectricalSource = "alternative-mqtt", Generation = "1" },
            F(90) with { ElectricalSource = "alternative-mqtt", Generation = "1" });
        Assert.Equal(2, result.Sources.Count);
        Assert.Null(result.Modes[0].PerformanceFactor);
        Assert.Equal("mixedSources", result.Modes[0].Status);
        Assert.Null(result.Combined!.PerformanceFactor);
        Assert.True(result.Modes[0].MultipleSources);
        Assert.All(result.Sources, group => Assert.Equal(4, group.Modes[0].PerformanceFactor));
        Assert.Empty(result.Exclusions);
    }

    [Fact]
    public void GapAndRestartInvalidateIntervalsWithoutZeroFilling()
    {
        var result = Analyze(F(0), F(60), F(90) with { ExclusionReason = "restart" }, F(120));
        Assert.Equal(0, result.ValidSeconds);
        Assert.Null(result.Modes[0].ElectricalKwh);
        Assert.Null(result.Modes[0].PerformanceFactor);
        Assert.Equal(120, result.Exclusions.Sum(e => e.Seconds));
    }

    [Fact]
    public void WindowAndSamplingPeriodsUseActualCoveredSeconds()
    {
        var analysis = new PeriodEfficiencyAnalysis(15, 105, 0);
        foreach (var frame in new[] { F(0), F(30) with { ExpectedNext = 90 }, F(90), F(120) }) analysis.Observe(frame);
        var heat = analysis.Finish().Modes[0];
        Assert.Equal(90, heat.ValidSeconds);
        Assert.Equal(.025, heat.ElectricalKwh!.Value, 10);
    }

    [Fact]
    public void MeasuredZeroHeatIsDifferentFromMissingEnergy()
    {
        var result = Analyze(F(0, thermal: 0), F(30, thermal: 0), F(60) with { ExclusionReason = "invalidPower" });
        Assert.Null(result.Modes[0].PerformanceFactor);
        Assert.Equal("insufficientEnergy", result.Modes[0].Status);
        Assert.Equal(30, result.Modes[0].ValidSeconds);
        Assert.Equal(60, result.Modes[0].ObservedSeconds);
    }

    private static EfficiencyObservation F(long time, double electric = 1000, double thermal = 4000) =>
        new(time, time + 30, "heat", 0, "heishamon-extra", "legacy", electric, thermal, time + 120, null);
    private static PeriodEfficiencyResult Analyze(params EfficiencyObservation[] frames)
    {
        var analysis = new PeriodEfficiencyAnalysis(0, frames[^1].Time, 0);
        foreach (var frame in frames) analysis.Observe(frame);
        return analysis.Finish();
    }
}
