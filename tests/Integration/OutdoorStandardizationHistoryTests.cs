using Cockpit.Application;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests
{
    [Fact]
    public async Task StandardizationOfTwoWeatherClassesMatchesRawColdAndWarmWithoutFlowOrEnergyImputation()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var first = new DateOnly(2026, 1, 1); var last = first.AddDays(14);
        var start = EnergyCalendar.Midnight(first); var at = start.ToUnixTimeSeconds();
        await Sql($"DELETE FROM SamplingPeriods; INSERT INTO SamplingPeriods VALUES ({at},300)");
        await Seed(14 * 288 + 3, (i, v) => {
            Alternative(v); v["outsideTemperature"] = i < 7 * 288 ? 0 : 2;
            v["heatPowerProduction"] = i < 7 * 288 ? 1600 : 3200;
        }, start, sampleSeconds: 300);
        using var raw = Raw();
        var expected = await raw.OutdoorComparisonAsync(first, last, first, last, default);
        var cold = await store.OutdoorComparisonAsync(first, last, first, last, default);
        var warm = await store.OutdoorComparisonAsync(first, last, first, last, default);
        SameCalculation(expected, cold); SameCalculation(expected, warm);
        Assert.Equal(14, cold.A.Cache!.BuiltDays); Assert.Equal(14, warm.A.Cache!.HitDays);
        var r = Assert.Single(warm.Standardizations);
        Assert.True(r.Ready); Assert.Equal(2, r.Classes.Count);
        Assert.All(r.Classes, c => Assert.Equal(7, warm.A.Bins.Single(b => b.LowerC == c.LowerC).HeatingDays));
        Assert.Equal(3, r.A.StandardizedPerformanceFactor!.Value, 8);
        Assert.Equal(0, r.ReferenceElectricalChangePercent!.Value, 8);
        Assert.All(warm.A.Bins, b => Assert.False(b.Flow!.ComparisonReady));
        Assert.Equal(warm.A.Classed.ThermalKwh, r.A.Measured.ThermalKwh);
        Assert.Equal(warm.A.Classed.ElectricalKwh, r.A.Measured.ElectricalKwh);
    }
}
