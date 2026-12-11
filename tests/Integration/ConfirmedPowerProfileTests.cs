using Cockpit.Application;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests
{
    [Theory]
    [InlineData("matching", 1)]
    [InlineData("wrongReceived", 2)]
    [InlineData("differentDevice", 2)]
    [InlineData("missingRaw", 2)]
    public async Task ConfirmedLegacyProfileJoinsModernMeterOnlyAfterEachSlotIsVerified(string scenario, int profiles)
    {
        using var store = Open(); await store.InitializeAsync(default);
        const string epochA = "bdf19344-f4b4-4a59-af3b-432a9afda001";
        const string epochB = "bdf19344-f4b4-4a59-af3b-432a9afda002";
        string Device(int i) => scenario == "differentDevice" && i == 2 ? "device-two" : "device-one";
        string Epoch(int i) => i < 2 ? epochA : epochB;
        await Seed(6, (i, v) => { Alternative(v, i < 4 ? MigratedGeneration(Device(i), Epoch(i)) : 1); v["outsideTemperature"] = 1; });
        await Sql("CREATE TABLE ShellySamples(Id TEXT,Time INTEGER,Generation TEXT,DeviceId TEXT,Heater REAL,HeaterReceived INTEGER,Heatpump REAL,HeatpumpReceived INTEGER)");
        for (var i = 0; i < 4; i++) {
            if (scenario == "missingRaw" && i == 2) continue;
            var time = Start.AddSeconds(i * 30).ToUnixTimeMilliseconds();
            var received = scenario == "wrongReceived" && i == 2 ? time + 1 : time;
            await Sql($"INSERT INTO ShellySamples VALUES('s{i}',{received},'{Epoch(i)}','{Device(i)}',800,{time},0,{time})");
        }
        var from = Start.ToUnixTimeSeconds(); var to = Start.AddSeconds(150);
        var before = await store.DiagnosticEfficiencyAsync(Start, to, new(0), default);
        var id = "legacy-shelly-ca-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("device-one")));
        await Sql($"INSERT INTO ConfirmedPowerProfiles VALUES('profile:{id}',{from},{from + 120},'confirmed-meter','pump:C;heater:A;W;scale=1')");
        await ConfirmPowerProfile(1, from + 120, from + 180);
        var result = await store.DiagnosticEfficiencyAsync(Start, to, new(0), default);
        Assert.Equal(profiles, result.Sources.Count);
        Assert.Equal(before.Modes[0].ElectricalKwh, result.Modes[0].ElectricalKwh);
        Assert.Equal(before.Modes[0].ThermalKwh, result.Modes[0].ThermalKwh);
        Assert.Equal(before.ValidSeconds, result.ValidSeconds);
        Assert.Equal(before.Exclusions, result.Exclusions);
        Assert.Equal(profiles == 1 ? 5d : null, result.Modes[0].PerformanceFactor);
        if (profiles == 1) Assert.Equal(3, Assert.Single(result.Sources).Provenance!.Sessions.Count);
        using var raw = Raw();
        SameCalculation(await raw.DiagnosticEfficiencyAsync(Start, to, new(0), default), result);
        var day = DateOnly.FromDateTime(Start.DateTime);
        Assert.Equal(profiles, (await store.OutdoorEfficiencyAsync(day, day.AddDays(1), default)).Sources.Count);
        if (scenario == "matching") {
            var generation = MigratedGeneration("device-one", epochA).ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
            await Sql($"INSERT INTO ConfirmedPowerProfiles VALUES('{generation}',{from},{from + 60},'different-meter','pump:C;heater:A;W;scale=1')");
            await Assert.ThrowsAsync<InvalidDataException>(() => store.DiagnosticEfficiencyAsync(Start, to, new(0), default));
        }
    }

    private Task ConfirmPowerProfile(int generation, long from, long to, string profile = "confirmed-meter", string channels = "pump:C;heater:A;W;scale=1") =>
        Sql($"INSERT INTO ConfirmedPowerProfiles VALUES('{generation}',{from},{to},'{profile}','{channels}')");

    [Fact]
    public async Task ConfirmedPiAndDockerSessionsShareOneFactorWithoutChangingMeasurements()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(90, (i, v) => { Alternative(v, i < 60 ? 1 : 2); if (i >= 60) v["alternativeHeatpumpPower"] = 1600; });
        var from = Start.ToUnixTimeSeconds(); var to = Start.AddSeconds(2670);
        var before = await store.DiagnosticEfficiencyAsync(Start, to, new(.5), default);
        Assert.Null(before.Modes[0].PerformanceFactor);
        await ConfirmPowerProfile(1, from, from + 1800);
        await ConfirmPowerProfile(2, from + 1800, from + 2700);
        var result = await store.DiagnosticEfficiencyAsync(Start, to, new(.5), default);
        var group = Assert.Single(result.Sources);
        Assert.Equal(new[] { "1", "2" }, group.Provenance!.Sessions.Select(s => s.Generation));
        Assert.False(result.Modes[0].MultipleSources);
        Assert.Equal(before.Modes[0].ElectricalKwh, result.Modes[0].ElectricalKwh);
        Assert.Equal(before.Modes[0].ThermalKwh, result.Modes[0].ThermalKwh);
        Assert.Equal(result.Modes[0].ThermalKwh!.Value / result.Modes[0].ElectricalKwh!.Value, result.Modes[0].PerformanceFactor);
        Assert.NotNull(result.Combined!.PerformanceFactor);
        // A different database has no operator evidence even with the same counters.
        await Sql("DELETE FROM ConfirmedPowerProfiles");
        Assert.Null((await store.DiagnosticEfficiencyAsync(Start, to, new(.5), default)).Modes[0].PerformanceFactor);
    }

    [Fact]
    public async Task ConfirmedProfileIdCannotCollideWithAnUnconfirmedGeneration()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(8, (i, v) => Alternative(v, i < 4 ? 1 : 2));
        var from = Start.ToUnixTimeSeconds();
        await ConfirmPowerProfile(1, from, from + 120, "2");
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(210), new(0), default);
        Assert.Equal(2, result.Sources.Count);
        Assert.Null(result.Modes[0].PerformanceFactor);
    }

    [Fact]
    public async Task BindingsAreLimitedToConfirmedTimesAndDoNotMergeDifferentChannels()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(8, (i, v) => Alternative(v, i < 4 ? 1 : 2));
        var from = Start.ToUnixTimeSeconds();
        await ConfirmPowerProfile(1, from, from + 60);
        await ConfirmPowerProfile(2, from + 120, from + 240);
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(210), new(0), default);
        Assert.Equal(2, result.Sources.Count); // Unconfirmed generation 1 remains separate.
        Assert.Null(result.Modes[0].PerformanceFactor);
        await Sql("DELETE FROM ConfirmedPowerProfiles");
        await ConfirmPowerProfile(1, from, from + 120);
        await ConfirmPowerProfile(2, from + 120, from + 240, "another-meter", "pump:A;heater:C;W;scale=1");
        Assert.Equal(2, (await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(210), new(0), default)).Sources.Count);
        await Sql("UPDATE ConfirmedPowerProfiles SET ProfileId='confirmed-meter'");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(210), new(0), default));
    }

    [Fact]
    public async Task ConfirmedProfilesInvalidatePeriodAndOutdoorCachesWithoutChangingEnergy()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var day = new DateOnly(2026, 1, 1);
        var start = EnergyCalendar.Midnight(day); var end = start.AddDays(1);
        await Seed(2900, (i, v) => { Alternative(v, i < 1440 ? 1 : 2); v["outsideTemperature"] = 5; }, start);
        await store.DiagnosticEfficiencyAsync(start, end, new(.5), default);
        await store.OutdoorComparisonAsync(day, day.AddDays(1), day, day.AddDays(1), default);
        Assert.Equal(1, (await store.DiagnosticEfficiencyAsync(start, end, new(.5), default)).Cache!.HitDays);
        var from = start.ToUnixTimeSeconds();
        await ConfirmPowerProfile(1, from, from + 43200);
        await ConfirmPowerProfile(2, from + 43200, from + 90000);
        using var raw = Raw();
        var actual = await store.DiagnosticEfficiencyAsync(start, end, new(.5), default);
        Assert.Equal(1, actual.Cache!.BuiltDays);
        Assert.NotNull(actual.Modes[0].PerformanceFactor);
        SameCalculation(await raw.DiagnosticEfficiencyAsync(start, end, new(.5), default), actual);
        SameCalculation(actual, await store.DiagnosticEfficiencyAsync(start, end, new(.5), default));
        var outdoor = await store.OutdoorComparisonAsync(day, day.AddDays(1), day, day.AddDays(1), default);
        Assert.Equal(1, outdoor.A.Cache!.BuiltDays);
        SameCalculation(await raw.OutdoorComparisonAsync(day, day.AddDays(1), day, day.AddDays(1), default), outdoor);
        SameCalculation(outdoor, await store.OutdoorComparisonAsync(day, day.AddDays(1), day, day.AddDays(1), default));
    }
}
