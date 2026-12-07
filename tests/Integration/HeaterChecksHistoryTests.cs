using Cockpit.Application;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests
{
    [Fact]
    public async Task HeaterCheckUsesMeasuredInternalHeaterAndAllObservedChargesBeyondDiaryLimit()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(441, (i, v) => {
            Alternative(v, heater: 200); v["sterilizationState"] = 0;
            v["internalHeaterState"] = 1;
            if (i % 4 is 1 or 2) { v["threeWayValveState"] = 1; v["heatPowerProduction"] = 0; v["dhwPowerProduction"] = 3000; }
        });
        var to = Start.AddSeconds(440 * 30);
        var diary = await store.DhwChargesAsync(Start, to, default);
        var before = await store.DiagnosticEfficiencyAsync(Start, to, new(0), default);
        var check = await store.HeaterChecksAsync(to, default);
        var after = await store.DiagnosticEfficiencyAsync(Start, to, new(0), default);
        Assert.Equal(110, diary.TotalCharges); Assert.Equal(100, diary.Charges.Count);
        Assert.Equal(110, check.NormalDhw.EligibleCharges); Assert.Equal("attention", check.NormalDhw.Status);
        Assert.Equal(20, check.NormalDhw.SharePercent!.Value, 8);
        Assert.Equal(110 * 60 * 200d / 3600000, check.NormalDhw.ProvenKwh, 8);
        Assert.Equal(before.Combined!.ElectricalKwh, after.Combined!.ElectricalKwh);
        Assert.Equal(before.Combined.PerformanceFactor, after.Combined.PerformanceFactor);
    }

    [Theory]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    [InlineData(true, true, 1)]
    public async Task HeaterCohortRequiresActualMeterAndKnownSterilization(bool meter, bool sterilizationKnown, int expected)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(5, (i, v) => {
            if (meter) Alternative(v, heater: 200);
            if (sterilizationKnown) v["sterilizationState"] = 0;
            v["internalHeaterState"] = 1;
            if (i is 1 or 2) { v["threeWayValveState"] = 1; v["heatPowerProduction"] = 0; v["dhwPowerProduction"] = 3000; }
        });
        var result = await store.HeaterChecksAsync(Start.AddSeconds(120), default);
        Assert.Equal(expected, result.NormalDhw.EligibleCharges);
        Assert.Equal("notAssessable", result.NormalDhw.Status);
    }

    [Theory]
    [InlineData("2026-03-30T12:00:00+02:00", "2026-03-29", 23)]
    [InlineData("2026-10-26T12:00:00+01:00", "2026-10-25", 25)]
    public async Task HeaterWeatherWindowsFollowBerlinCalendarAcrossClockChanges(string until, string day, int hours)
    {
        using var store = Open(); await store.InitializeAsync(default);
        var result = await store.HeaterChecksAsync(DateTimeOffset.Parse(until), default);
        var actual = Assert.Single(result.MildWeather.Days, d => d.Date == day);
        Assert.Equal(hours * 3600, actual.To - actual.From);
        Assert.Equal(7, result.MildWeather.Days.Count);
    }

    [Fact]
    public async Task HeaterCheckRejectsFractionalTimeAndHonorsCancellation()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Assert.ThrowsAsync<HistoryRequestException>(() => store.HeaterChecksAsync(Start.AddMilliseconds(1), default));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.HeaterChecksAsync(Start, cancellation.Token));
    }
    [Fact]
    public async Task WeatherCheckUsesPriorFullBerlinDayAndExcludesDhwAndRawDefrost()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var start = DateTimeOffset.Parse("2026-01-01T00:00:00+01:00");
        await Seed(2881, (i, v) => {
            Alternative(v, heater: 300); v["outsideTemperature"] = 5; v["internalHeaterState"] = 1;
            if (i < 960) { v["threeWayValveState"] = 1; v["dhwPowerProduction"] = 3000; v["heatPowerProduction"] = 0; }
            else if (i < 1920) v["defrostState"] = 1;
        }, start);
        var r = await store.HeaterChecksAsync(start.AddDays(1), default);
        var day = Assert.Single(r.MildWeather.Days, d => d.Date == "2026-01-01");
        Assert.Equal(86400, day.TemperatureSeconds); Assert.Equal(5, day.MeanTemperatureC);
        Assert.Equal(2.4, r.MildWeather.ProvenKwh, 8);
        Assert.Equal("attention", r.MildWeather.Status);
        Assert.DoesNotContain(r.MildWeather.Days, d => d.Date == "2026-01-02");
    }

}
