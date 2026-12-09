using Cockpit.Application;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests
{
    [Fact]
    public async Task DhwDiarySharesEnergyAccountingAndKeepsDefrostInsideOneCharge()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(34, (i, values) => {
            values["threeWayValveState"] = i is >= 1 and <= 30 ? 1 : 0;
            values["dhwPowerConsumption"] = 2400; values["dhwPowerProduction"] = 7200;
            values["dhwTemperature"] = 40 + i * 0.2; values["sterilizationState"] = 0;
            if (i is >= 10 and <= 12) { values["defrostState"] = 1; values["threeWayValveState"] = 0; }
        });
        var to = Start.AddSeconds(990);
        var diary = await store.DhwChargesAsync(Start, to, default);
        var period = await store.DiagnosticEfficiencyAsync(Start, to, new(0), default);
        var charge = Assert.Single(diary.Charges);
        Assert.Equal(900, charge.DurationSeconds); Assert.Equal(900, charge.KnownSeconds);
        Assert.True(charge.StartObserved); Assert.True(charge.EndObserved);
        Assert.Equal("complete", charge.Status); Assert.Equal("normal", charge.Kind);
        Assert.Equal(3, charge.Energy.PerformanceFactor);
        Assert.Equal(period.Modes[1].ThermalKwh, charge.Energy.ThermalKwh);
        Assert.Equal(period.Modes[1].ElectricalKwh, charge.Energy.ElectricalKwh);
        Assert.Equal(period.Modes[1].DefrostElectricalKwh, charge.Energy.DefrostElectricalKwh);
        Assert.Equal(40.2, charge.StartTemperatureC!.Value, 10);
        Assert.Equal(46.2, charge.EndTemperatureC!.Value, 10);
        Assert.Equal(6, charge.TemperatureRiseK!.Value, 10);
    }

    [Fact]
    public async Task DhwDiaryDoesNotTurnTankStandbyIntoCharges()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(10, (_, values) => {
            values["threeWayValveState"] = 1; values["compressorFrequency"] = 0;
            values["dhwPowerProduction"] = 0; values["dhwPowerConsumption"] = 50;
        });
        Assert.Empty((await store.DhwChargesAsync(Start, Start.AddSeconds(270), default)).Charges);
    }

    [Fact]
    public async Task DhwDiaryLeavesClippedChargesAndMissingFlagsExplicit()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(34, (i, values) => {
            values["threeWayValveState"] = i is >= 1 and <= 30 ? 1 : 0;
            values["dhwPowerConsumption"] = 2400; values["dhwPowerProduction"] = 7200;
        });
        var charge = Assert.Single((await store.DhwChargesAsync(Start.AddSeconds(600), Start.AddSeconds(900), default)).Charges);
        Assert.Equal(300, charge.DurationSeconds); Assert.True(charge.LeftClipped); Assert.True(charge.RightClipped);
        Assert.False(charge.StartObserved); Assert.False(charge.EndObserved);
        Assert.Equal("unknown", charge.Kind); Assert.Equal("unknown", charge.SterilizationEvidence);
        Assert.Null(charge.StartTemperatureC); Assert.Null(charge.EndTemperatureC);
    }

    [Fact]
    public async Task DhwDiaryDoesNotJoinChargesAcrossLongUnknownActivity()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(34, (i, values) => {
            values["threeWayValveState"] = i is >= 1 and <= 30 ? 1 : 0;
            values["dhwPowerConsumption"] = 2400; values["dhwPowerProduction"] = 7200;
            values["dhwTemperature"] = 45; values["sterilizationState"] = 0;
            if (i is >= 5 and <= 15) values.Remove("threeWayValveState");
        });
        var diary = await store.DhwChargesAsync(Start, Start.AddSeconds(990), default);
        Assert.Equal(2, diary.TotalCharges); Assert.Equal(0, diary.CompleteCharges);
        Assert.All(diary.Charges, charge => Assert.Equal("partial", charge.Status));
        Assert.True(diary.Charges.Sum(c => c.Energy.ValidSeconds) < 900);
        var period = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(990), new(0), default);
        Assert.Equal(period.Modes[1].ElectricalKwh!.Value, diary.ElectricalKwh!.Value, 10);
    }

    [Fact]
    public async Task DhwDiarySelectingInsideLongDhwDefrostReturnsPartialCharge()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(30, (i, values) => {
            values.Remove("operatingMode"); values["threeWayValveState"] = i < 2 ? 1 : 0;
            values["defrostState"] = i < 2 ? 0 : 1;
            values["dhwPowerConsumption"] = 2400; values["dhwPowerProduction"] = 7200;
        });
        var charge = Assert.Single((await store.DhwChargesAsync(Start.AddSeconds(600), Start.AddSeconds(660), default)).Charges);
        Assert.True(charge.LeftClipped); Assert.True(charge.RightClipped);
        Assert.Equal(60, charge.Energy.ValidSeconds);
        Assert.Equal(2400d * 60 / 3600000, charge.Energy.ElectricalKwh!.Value, 10);
    }

    [Fact]
    public async Task DhwDiaryRetainsMeasuredHeaterAndSourceChanges()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(34, (i, values) => {
            Alternative(values, i < 15 ? 1 : 2, heater: 200);
            values["threeWayValveState"] = i is >= 1 and <= 30 ? 1 : 0;
            values["dhwPowerProduction"] = 3200; values["dhwTemperature"] = 45;
            values["sterilizationState"] = i == 20 ? 1 : 0; values["internalHeaterState"] = 1;
        });
        var charge = Assert.Single((await store.DhwChargesAsync(Start, Start.AddSeconds(990), default)).Charges);
        Assert.Equal("sterilization", charge.Kind); Assert.True(charge.HeaterReported);
        Assert.Equal(2, charge.Sources.Count); Assert.True(charge.Energy.MultipleSources);
        Assert.Equal(0.05, charge.Energy.AuxiliaryElectricalKwh!.Value, 10);
        Assert.Null(charge.Energy.PerformanceFactor);
        Assert.Equal("mixedSources", charge.Energy.Status);
    }

    [Fact]
    public async Task DhwDiaryValidatesRangeAndHonorsCancellation()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Assert.ThrowsAsync<HistoryRequestException>(() => store.DhwChargesAsync(Start, Start.AddDays(32), default));
        await Assert.ThrowsAsync<HistoryRequestException>(() => store.DhwChargesAsync(Start.AddMilliseconds(1), Start.AddHours(1), default));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DhwChargesAsync(Start, Start.AddHours(1), cancellation.Token));
    }
}
