using Cockpit.Application;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests : IDisposable
{
    [Fact]
    public async Task ShortRecordedDefrostKeepsItsEnergyWhenCompressorValueIsMissing()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(4, (i, values) => {
            if (i == 1) { values.Remove("compressorFrequency"); values["defrostState"] = 1; }
        });
        var to = Start.AddSeconds(90);
        var cycles = await store.CyclesAsync(Start, to, default);
        var energy = await store.DiagnosticEfficiencyAsync(Start, to, new(0), default);
        Assert.Equal(60, cycles.HeatingSeconds);
        Assert.Equal(30, cycles.DefrostRunSeconds);
        Assert.Equal(30, cycles.DefrostSeconds);
        Assert.Equal(90, energy.ValidSeconds);
        Assert.Equal(30, energy.Modes[0].DerivedModeSeconds);
        Assert.Equal(1000d * 30 / 3600000, energy.Modes[0].DefrostElectricalKwh!.Value, 10);
    }

    [Theory]
    [InlineData(10, 360)]
    [InlineData(11, 60)]
    public async Task ActiveDefrostDoesNotHideCompressorOutages(int missingSlots, long expectedValid)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(missingSlots + 3, (i, values) => {
            values["defrostState"] = 1;
            if (i >= 1 && i <= missingSlots) values.Remove("compressorFrequency");
        });
        var to = Start.AddSeconds((missingSlots + 2) * 30);
        var cycles = await store.CyclesAsync(Start, to, default);
        var energy = await store.DiagnosticEfficiencyAsync(Start, to, new(0), default);
        Assert.Equal(expectedValid, cycles.RunSeconds);
        Assert.Equal(expectedValid, cycles.DefrostRunSeconds);
        Assert.Equal(expectedValid, energy.ValidSeconds);
        Assert.Equal(expectedValid * 1000d / 3600000, energy.Modes[0].ElectricalKwh!.Value, 10);
        Assert.Equal(4, energy.Modes[0].PerformanceFactor);
        Assert.Equal(missingSlots > 10 ? missingSlots * 30 : 0, cycles.SystemOutageSeconds);
    }

    [Fact]
    public async Task SelectingInsideDefrostPreservesTheHistoricalMode()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(8, (i, v) => { Alternative(v); v["dhwPowerProduction"] = 3000;
            v["threeWayValveState"] = i == 0 ? 1 : 0; v["defrostState"] = i == 0 ? 0 : 1; });
        var result = await store.DiagnosticEfficiencyAsync(Start.AddSeconds(120), Start.AddSeconds(210), new(0), default);
        Assert.Equal(0, result.Modes[0].ValidSeconds);
        Assert.Equal(90, result.Modes[1].ValidSeconds);
        Assert.Equal(3000d / 800, result.Modes[1].PerformanceFactor);
    }

    [Fact]
    public async Task SelectingDeepInsideDhwDefrostDoesNotRequireOperatingModeForTankValve()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(30, (i, values) => {
            values.Remove("operatingMode");
            values["threeWayValveState"] = i < 2 ? 1 : 0;
            values["defrostState"] = i < 2 ? 0 : 1;
            values["dhwPowerConsumption"] = 2000;
            values["dhwPowerProduction"] = 6000;
        });
        var result = await store.DiagnosticEfficiencyAsync(Start.AddSeconds(600), Start.AddSeconds(660), new(0), default);
        Assert.Equal(0, result.Modes[0].ValidSeconds);
        Assert.Equal(60, result.Modes[1].ValidSeconds);
        Assert.Equal(2000d * 60 / 3600000, result.Modes[1].ElectricalKwh!.Value, 10);
        Assert.Equal(3, result.Modes[1].PerformanceFactor);
    }
    [Fact]
    public async Task HistoricalQualityAndLowPowerAreIndependentOfLiveCopFilters()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(3, (_, v) => { v["compressorFrequency"] = 0; v["heatpumpState"] = 0;
            v["heatPowerConsumption"] = 50; v["heatPowerProduction"] = 0; });
        await Sql("UPDATE Samples SET Received=Received-600000");
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(60), new(0), default);
        Assert.Equal(60, result.ValidSeconds);
        Assert.Equal(0, result.Modes[0].RunningElectricalKwh);
        Assert.Equal(50d / 60000, result.Modes[0].StandbyElectricalKwh!.Value, 10);
        Assert.Equal(50d / 60000, result.Combined!.ElectricalKwh!.Value, 10);
    }

    [Fact]
    public async Task DefrostAndExternalHeaterEnergyAreBookedToPreviousHotWaterMode()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(4, (i, v) => { Alternative(v, heater: 200); v["dhwPowerProduction"] = 3000;
            v["threeWayValveState"] = i == 0 ? 1 : 0; v["defrostState"] = i == 0 ? 0 : 1; });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(90), new(0), default);
        Assert.Equal(90, result.Modes[1].ValidSeconds);
        Assert.Equal(3, result.Modes[1].PerformanceFactor);
        Assert.Equal(1000d * 60 / 3600000, result.Modes[1].DefrostElectricalKwh!.Value, 10);
        Assert.Equal(200d * 90 / 3600000, result.Modes[1].AuxiliaryElectricalKwh!.Value, 10);
    }
    [Theory]
    [InlineData(10, 360)]
    [InlineData(11, 60)]
    public async Task UnknownModeUsesBothNeighborsOnlyUpToFiveMinutes(int unknownSlots, long expectedValid)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(unknownSlots + 3, (i, v) => { if (i >= 1 && i <= unknownSlots) v.Remove("threeWayValveState"); });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds((unknownSlots + 2) * 30), new(0), default);
        Assert.Equal(expectedValid, result.ValidSeconds);
        Assert.Equal(expectedValid * 1000d / 3600000, result.Modes[0].ElectricalKwh!.Value, 10);
        Assert.Equal(4, result.Modes[0].PerformanceFactor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownBetweenDefrostAndHeatingUsesHeatingChannels(bool reverse)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(4, (i, v) => {
            v["defrostState"] = i == (reverse ? 2 : 0) ? 1 : 0;
            if (i == 1) v.Remove("threeWayValveState");
        });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(90), new(0), default);
        Assert.Equal(90, result.Modes[0].ValidSeconds);
        Assert.Equal(4, result.Modes[0].PerformanceFactor);
    }

    [Fact]
    public async Task DifferentNeighborsAssignUnknownEnergyToFollowingMode()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(4, (i, v) => {
            v["dhwPowerConsumption"] = 2000; v["dhwPowerProduction"] = 6000;
            if (i == 1) v.Remove("threeWayValveState");
            if (i >= 2) v["threeWayValveState"] = 1;
        });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(90), new(0), default);
        Assert.Equal(30, result.Modes[0].ValidSeconds);
        Assert.Equal(60, result.Modes[1].ValidSeconds);
        Assert.Equal(30, result.Modes[1].DerivedModeSeconds);
        Assert.Equal(2000d * 60 / 3600000, result.Modes[1].ElectricalKwh!.Value, 10);
        Assert.Equal(3, result.Modes[1].PerformanceFactor);
        Assert.Empty(result.Exclusions);
    }

    [Fact]
    public async Task AssignedModeDoesNotFillMissingEnergy()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(4, (i, v) => {
            if (i == 1) { v.Remove("threeWayValveState"); v.Remove("heatPowerConsumption"); }
        });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(90), new(0), default);
        Assert.Equal(30, result.ValidSeconds);
        Assert.Contains(result.Exclusions, e => e.Reason == "invalidPower" && e.Seconds == 60);
    }

    [Theory]
    [InlineData("threeWayValveState")]
    [InlineData("compressorFrequency")]
    public async Task WindowInsideDerivedHotWaterUsesOnlyRecordedDhwEnergy(string missingKey)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(13, (i, v) => {
            v["threeWayValveState"] = 1;
            v["dhwPowerConsumption"] = 2000; v["dhwPowerProduction"] = 6000;
            if (i >= 1 && i <= 10) v.Remove(missingKey);
        });
        var result = await store.DiagnosticEfficiencyAsync(Start.AddSeconds(90), Start.AddSeconds(180), new(0), default);
        Assert.Equal(0, result.Modes[0].ValidSeconds);
        Assert.Equal(90, result.Modes[1].ValidSeconds);
        Assert.Equal(90, result.Modes[1].DerivedModeSeconds);
        Assert.Equal(3, result.Modes[1].PerformanceFactor);
        Assert.Equal(2000d * 90 / 3600000, result.Modes[1].ElectricalKwh!.Value, 10);
    }

    [Theory]
    [InlineData("valid", true)]
    [InlineData("invalidQuality", false)]
    [InlineData("retained", false)]
    [InlineData("bothPositive", false)]
    [InlineData("bothZero", false)]
    [InlineData("tooHigh", false)]
    public async Task HeatEvidenceSelectsTheSameModeForRuntimeAndEnergy(string kind, bool useHeat)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(4, (i, v) => {
            Alternative(v, heater: 17.5); v["alternativeHeatpumpPower"] = 1285.1;
            v["threeWayValveState"] = i < 2 ? 0 : 1;
            v["heatPowerProduction"] = i < 2 ? 5224 : 0;
            v["dhwPowerProduction"] = i < 2 ? 0 : 6000;
            if (i == 1) {
                v.Remove("threeWayValveState");
                if (kind == "bothPositive") v["dhwPowerProduction"] = 1000;
                if (kind == "bothZero") v["heatPowerProduction"] = 0;
                if (kind == "tooHigh") v["heatPowerProduction"] = 50001;
            }
        });
        var time = Start.AddSeconds(30).ToUnixTimeSeconds();
        if (kind == "invalidQuality") await Sql($"UPDATE Samples SET Quality=2 WHERE Key='heatPowerProduction' AND Time={time}");
        if (kind == "retained") await Sql($"UPDATE Samples SET Retained=1 WHERE Key='heatPowerProduction' AND Time={time}");
        var from = Start.AddSeconds(30); var to = Start.AddSeconds(60);
        var cycle = await store.CyclesAsync(from, to, default);
        var energy = await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        Assert.Equal(useHeat ? 30 : 0, cycle.HeatingSeconds);
        Assert.Equal(useHeat ? 0 : 30, cycle.HotWaterSeconds);
        Assert.Equal(30, cycle.RunSeconds);
        var section = Assert.Single(cycle.Timeline);
        Assert.Equal(useHeat ? "heatChannel" : "followingMode", section.AssignmentBasis);
        var assigned = energy.Modes[useHeat ? 0 : 1];
        Assert.Equal(30, assigned.ValidSeconds);
        Assert.Equal(30, assigned.DerivedModeSeconds);
        Assert.Equal((1285.1 + 17.5) * 30 / 3600000, assigned.ElectricalKwh!.Value, 10);
        Assert.Equal(useHeat ? 5224d * 30 / 3600000 : kind == "bothPositive" ? 1000d * 30 / 3600000 : 0, assigned.ThermalKwh!.Value, 10);
        Assert.Empty(energy.Exclusions);
    }

    private readonly string folder = Path.Combine(Path.GetTempPath(), "cockpit-diagnostic-efficiency-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(folder, "history.db");
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
    private SqliteHistoryStore Open() => new(Database, SourceKind.Simulator, new());

    private async Task Seed(int count, Action<int, Dictionary<string, double>>? change = null, DateTimeOffset? start = null, int sampleSeconds = 30)
    {
        await using var db = new SqliteConnection($"Data Source={Database}"); await db.OpenAsync();
        using var tx = db.BeginTransaction(); using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO Samples(Key,Time,Value,Quality,Received,Retained) VALUES($key,$time,$value,1,$received,0)";
        foreach (var name in new[] { "$key", "$time", "$value", "$received" }) cmd.Parameters.AddWithValue(name, 0);
        for (var i = 0; i < count; i++)
        {
            var values = new Dictionary<string, double> { ["heatPowerConsumption"] = 1000, ["coolPowerConsumption"] = 0,
                ["dhwPowerConsumption"] = 0, ["heatPowerProduction"] = 4000, ["dhwPowerProduction"] = 0,
                ["heatpumpState"] = 1, ["compressorFrequency"] = 35, ["defrostState"] = 0,
                ["internalHeaterState"] = 0, ["operatingMode"] = 4, ["threeWayValveState"] = 0 };
            change?.Invoke(i, values);
            var time = (start ?? Start).AddSeconds(i * sampleSeconds).ToUnixTimeSeconds();
            foreach (var (key, value) in values)
            {
                cmd.Parameters["$key"].Value = key; cmd.Parameters["$time"].Value = time;
                cmd.Parameters["$value"].Value = value; cmd.Parameters["$received"].Value = time * 1000;
                await cmd.ExecuteNonQueryAsync();
            }
        }
        tx.Commit();
    }
    private async Task Sql(string sql)
    {
        await using var db = new SqliteConnection($"Data Source={Database}"); await db.OpenAsync();
        using var cmd = db.CreateCommand(); cmd.CommandText = sql; await cmd.ExecuteNonQueryAsync();
    }
    private static void Alternative(Dictionary<string, double> v, double generation = 1, double heater = 0)
    {
        v["alternativePowerEnabled"] = 1; v["alternativePowerGeneration"] = generation;
        v["alternativeHeatpumpPower"] = 800; v["alternativeHeaterPower"] = heater;
    }

    [Fact]
    public async Task HeatingAndHotWaterIntegrateIndependentMatchedEnergyPairs()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(6, (i, v) => {
            if (i < 3) { v["heatPowerConsumption"] = i == 0 ? 1000 : 6000; v["heatPowerProduction"] = i == 0 ? 3000 : 12000; }
            else { v["threeWayValveState"] = 1; v["heatPowerConsumption"] = 0; v["dhwPowerConsumption"] = 2000; v["dhwPowerProduction"] = 6000; }
        });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(150), new(0), default);
        Assert.Equal(27d / 13, result.Modes[0].PerformanceFactor!.Value, 10);
        Assert.Equal(3, result.Modes[1].PerformanceFactor);
        Assert.Equal(90, result.Modes[0].ValidSeconds); Assert.Equal(60, result.Modes[1].ValidSeconds);
        Assert.Empty(result.Exclusions);
        Assert.Equal(0, result.MinimumElectricalKwh);
    }

    [Fact]
    public async Task AlternativeAndExtraGenerationsStaySeparate()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(6, (i, v) => { if (i >= 2) Alternative(v, i >= 4 ? 2 : 1); });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(150), new(0), default);
        Assert.Equal(3, result.Sources.Count);
        Assert.True(result.Modes[0].MultipleSources); Assert.Null(result.Modes[0].PerformanceFactor);
        Assert.Equal("mixedSources", result.Modes[0].Status);
        Assert.Equal(new double?[] { 4, 5, 5 }, result.Sources.Select(s => s.Modes[0].PerformanceFactor));
        Assert.Empty(result.Exclusions);
    }

    [Theory]
    [InlineData("retained")]
    [InlineData("stale")]
    [InlineData("missing")]
    public async Task InvalidSourceMarkersNeverFallBackToExtra(string kind)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(3, (_, v) => Alternative(v));
        var time = Start.AddSeconds(30).ToUnixTimeSeconds();
        await Sql(kind == "missing" ? $"DELETE FROM Samples WHERE Key='alternativePowerEnabled' AND Time={time}"
            : $"UPDATE Samples SET {(kind == "retained" ? "Retained=1" : "Received=Received-121000")} WHERE Key='alternativePowerEnabled' AND Time={time}");
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(60), new(0), default);
        if (kind == "stale") { Assert.Equal(60, result.ValidSeconds); Assert.Equal(5, result.Modes[0].PerformanceFactor); }
        else { Assert.Equal(0, result.ValidSeconds); Assert.Null(result.Modes[0].PerformanceFactor);
            Assert.Equal(60, result.Exclusions.Single(e => e.Reason == "invalidSource").Seconds); }
    }

    [Theory]
    [InlineData("defrostState")]
    [InlineData("internalHeaterState")]
    [InlineData("alternativeHeaterPower")]
    public async Task DefrostAndHeaterIntervalsAreIncluded(string key)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(3, (_, v) => { Alternative(v); v[key] = 1; });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(60), new(0), default);
        Assert.Equal(60, result.ValidSeconds); Assert.NotNull(result.Modes[0].PerformanceFactor);
        Assert.Empty(result.Exclusions);
    }

    [Fact]
    public async Task MissingLeadingMarkersWithRecordedExternalPowersNeverBecomeLegacyExtra()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(4, (_, v) => Alternative(v));
        await Sql($"DELETE FROM Samples WHERE Key='alternativePowerEnabled' AND Time<{Start.AddSeconds(60).ToUnixTimeSeconds()}");
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(90), new(0), default);
        Assert.Equal(30, result.ValidSeconds);
        Assert.Equal("alternative-mqtt", Assert.Single(result.Sources).ElectricalSource);
        Assert.Equal(60, result.Exclusions.Single(e => e.Reason == "invalidSource").Seconds);
    }

    [Theory]
    [InlineData("retained")]
    [InlineData("stale")]
    [InlineData("quality")]
    [InlineData("restart")]
    [InlineData("gap")]
    public async Task InvalidPowerAndRecorderBoundariesNeverProduceEnergy(string kind)
    {
        using var store = Open(); await store.InitializeAsync(default); await Seed(3);
        var time = Start.AddSeconds(30).ToUnixTimeSeconds();
        await Sql(kind switch {
            "restart" => $"INSERT INTO Events(Time,Kind,Key,Message) VALUES({time + 1},'system','recorder','start')",
            "gap" => $"DELETE FROM Samples WHERE Time={time}",
            _ => $"UPDATE Samples SET {(kind == "retained" ? "Retained=1" : kind == "stale" ? "Received=Received-121000" : "Quality=2")} WHERE Key='heatPowerProduction' AND Time={time}"
        });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(60), new(0), default);
        Assert.Equal(kind is "stale" or "restart" ? 60 : 0, result.ValidSeconds);
        if (kind is "stale" or "restart") Assert.Equal(4, result.Modes[0].PerformanceFactor);
        else Assert.Null(result.Modes[0].PerformanceFactor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ZeroHeatCanBeMeasuredButZeroElectricityCannotDefineARatio(bool zeroElectricity)
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(3, (_, v) => v[zeroElectricity ? "heatPowerConsumption" : "heatPowerProduction"] = 0);
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(60), new(0), default);
        Assert.Null(result.Modes[0].PerformanceFactor);
        Assert.Equal(60, result.ValidSeconds);
    }

    [Theory]
    [InlineData("2026-03-29", 23)]
    [InlineData("2026-10-25", 25)]
    public async Task SelectedLocalDaysUseActualUtcDuration(string date, int hours)
    {
        using var store = Open(); await store.InitializeAsync(default);
        var from = EnergyCalendar.Midnight(DateOnly.Parse(date));
        var to = EnergyCalendar.Midnight(DateOnly.Parse(date).AddDays(1));
        await Seed(3, start: from);
        var result = await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        Assert.Equal(hours * 3600, result.ExpectedSeconds); Assert.Equal(60, result.ValidSeconds);
        Assert.Equal("partial", result.Modes[0].Status);
    }

    [Fact]
    public async Task RangeIsBoundedAndCancellationIsHonored()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Assert.ThrowsAsync<HistoryRequestException>(() => store.DiagnosticEfficiencyAsync(Start, Start.AddDays(91), new(0), default));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DiagnosticEfficiencyAsync(Start, Start.AddHours(1), new(0), cancellation.Token));
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}
