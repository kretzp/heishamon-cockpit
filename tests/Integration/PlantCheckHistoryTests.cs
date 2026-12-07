using Cockpit.Application;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests
{
    [Fact]
    public async Task PlantCheckSharesEnergyAndKeepsHeaterMeterSeparateFromFlag()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(5, (i, v) => { Alternative(v, heater: 15); v["internalHeaterState"] = i == 1 || i == 2 ? 1 : 0;
            v["defrostState"] = i == 2 ? 1 : 0; });
        var to = Start.AddSeconds(120);
        var result = await store.PlantCheckAsync(Start, to, new(0), default);
        var energy = await store.DiagnosticEfficiencyAsync(Start, to, new(0), default);
        var cycles = await store.CyclesAsync(Start, to, default);
        Assert.Equal(energy.Combined, result.Energy.Combined);
        Assert.Equal(cycles.ShortCycling, result.Cycling);
        Assert.Equal(120, result.Heater.CoveredSeconds); Assert.Equal(60, result.Heater.ActiveSeconds);
        Assert.Equal(30, result.Heater.DefrostSeconds); Assert.Equal(30, result.Heater.HeatingSeconds);
        Assert.Equal(15d * 120 / 3600000, result.Energy.Combined!.AuxiliaryElectricalKwh!.Value, 10);
        Assert.Equal("observed", result.Findings.Single(f => f.RuleId == "recorded-heater-use").Status);
    }

    [Fact]
    public async Task OffSignalWithBaselinePowerDoesNotBecomeHeaterUse()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(3, (_, v) => Alternative(v, heater: 20));
        var result = await store.PlantCheckAsync(Start, Start.AddSeconds(60), new(0), default);
        Assert.Equal(0, result.Heater.ActiveSeconds);
        Assert.Equal("normal", result.Findings.Single(f => f.RuleId == "recorded-heater-use").Status);
    }

    [Fact]
    public async Task HeaterSignalRequiresRecordedQualityAndNeverBridgesAnOutage()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(15, (_, v) => v["internalHeaterState"] = 1);
        var first = Start.ToUnixTimeSeconds();
        await Sql($"DELETE FROM Samples WHERE Time>{first} AND Time<{first + 390}");
        await Sql($"UPDATE Samples SET Retained=1 WHERE Time={first + 390} AND Key='internalHeaterState'");
        var result = await store.PlantCheckAsync(Start, Start.AddSeconds(420), new(0), default);
        Assert.Equal(30, result.Heater.ActiveSeconds); Assert.Equal(30, result.Heater.CoveredSeconds);
        Assert.Equal(390, result.Heater.UnknownSeconds);
        Assert.Equal("partial", result.Findings.Single(f => f.RuleId == "recorded-runtime-coverage").Status);
        Assert.True(result.Runtime.SystemOutageSeconds > 300);
    }

    [Fact]
    public async Task EmptyPlantCheckIsNeverAnAllClear()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var result = await store.PlantCheckAsync(Start, Start.AddHours(1), new(0), default);
        Assert.All(result.Findings, f => Assert.Equal("notAssessable", f.Status));
        Assert.Equal(3600, result.Heater.UnknownSeconds);
    }

    [Fact]
    public async Task FullyRecordedCoolingRemainsAnExplicitScopeExclusion()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(3, (_, v) => v["operatingMode"] = 1);
        var result = await store.PlantCheckAsync(Start, Start.AddSeconds(60), new(0), default);
        Assert.Equal("normal", result.Findings.Single(f => f.RuleId == "recorded-runtime-coverage").Status);
        Assert.Equal("cooling", Assert.Single(result.Energy.Exclusions).Reason);
        Assert.Equal(60, Assert.Single(result.Energy.Exclusions).Seconds);
        Assert.Equal(60, result.Heater.CoveredSeconds);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(8, 0)]
    [InlineData(1, 1)]
    public async Task PlantCheckRejectsInvalidRanges(int days, int fractionalMilliseconds)
    {
        using var store = Open(); await store.InitializeAsync(default);
        var error = await Assert.ThrowsAsync<HistoryRequestException>(() => store.PlantCheckAsync(
            Start.AddMilliseconds(fractionalMilliseconds), Start.AddDays(days), new(0), default));
        Assert.Equal("invalid_plant_check_range", error.Code);
    }

    [Fact]
    public async Task PlantCheckHonorsCancellation()
    {
        using var store = Open(); await store.InitializeAsync(default);
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PlantCheckAsync(Start, Start.AddHours(1), new(0), cancellation.Token));
    }
}
