using System.Security.Cryptography;
using System.Text;
using Cockpit.Domain;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests
{
    private static double MigratedGeneration(string device, string epoch)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(device + ":" + epoch));
        long value = 0;
        foreach (var b in bytes.Take(6)) value = (value << 8) | b;
        return (1L << 50) + value;
    }

    [Theory]
    [InlineData("matching", 1)]
    [InlineData("missingRaw", 2)]
    [InlineData("wrongChannels", 2)]
    [InlineData("wrongHash", 2)]
    [InlineData("wrongReceived", 2)]
    [InlineData("differentDevice", 2)]
    [InlineData("modern", 2)]
    public async Task LegacySessionsMergeOnlyWithExactRecordedProvenance(string scenario, int profiles)
    {
        using var store = Open(); await store.InitializeAsync(default);
        const string epochA = "bdf19344-f4b4-4a59-af3b-432a9afda001";
        const string epochB = "bdf19344-f4b4-4a59-af3b-432a9afda002";
        string Device(int i) => scenario == "differentDevice" && i >= 2 ? "device-two" : "device-one";
        string Epoch(int i) => i < 2 ? epochA : epochB;
        await Seed(5, (i, values) => {
            Alternative(values, scenario == "modern" && i >= 2 ? 1 : MigratedGeneration(Device(i), Epoch(i)));
            values["outsideTemperature"] = 1;
        });
        await Sql("CREATE TABLE ShellySamples(Id TEXT,Time INTEGER,Generation TEXT,DeviceId TEXT,Heater REAL,HeaterReceived INTEGER,Heatpump REAL,HeatpumpReceived INTEGER)");
        for (var i = 0; i < 5; i++)
        {
            if (scenario == "missingRaw" && i >= 2) continue;
            var time = Start.AddSeconds(i * 30).ToUnixTimeMilliseconds();
            var primary = scenario == "wrongChannels" && i >= 2 ? 0 : 800;
            var auxiliary = scenario == "wrongChannels" && i >= 2 ? 800 : 0;
            var epoch = scenario == "wrongHash" && i >= 2 ? epochA : Epoch(i);
            var received = scenario == "matching" ? time + 2000 : scenario == "wrongReceived" && i >= 2 ? time + 1 : time;
            if (scenario == "matching") {
                await Sql($"INSERT INTO ShellySamples VALUES('a{i}',{received},'{epoch}','{Device(i)}',0,{time},800,{time})");
                await Sql($"INSERT INTO ShellySamples VALUES('zz{i}',{time + 1000},'{epoch}','{Device(i)}',0,{time - 1},800,{time - 1})");
            }
            await Sql($"INSERT INTO ShellySamples VALUES('z{i}',{received},'{epoch}','{Device(i)}',{primary},{time},{auxiliary},{time})");
        }
        if (scenario == "matching") await Sql("UPDATE Samples SET Received=Received+2000 WHERE Key IN ('alternativePowerEnabled','alternativePowerGeneration')");
        var energy = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(120), new(0), default);
        Assert.True(energy.AnalysisComplete);
        Assert.Equal(profiles, energy.Sources.Count);
        Assert.Equal(120, energy.ValidSeconds);
        Assert.Equal(800d * 120 / 3600000, energy.Modes[0].ElectricalKwh!.Value, 10);
        Assert.Equal(4000d * 120 / 3600000, energy.Modes[0].ThermalKwh!.Value, 10);
        Assert.Equal(profiles == 1 ? 5d : null, energy.Modes[0].PerformanceFactor);
        if (profiles == 1) {
            var provenance = Assert.Single(energy.Sources).Provenance!;
            Assert.Equal(2, provenance.Sessions.Count);
            Assert.Equal(new[] { MigratedGeneration("device-one", epochA).ToString("F0"), MigratedGeneration("device-one", epochB).ToString("F0") }, provenance.Sessions.Select(s => s.Generation));
            Assert.Equal("shelly-import-slot-v1", provenance.Profile.Method);
            Assert.Equal("C:heatpump;A:internal-heater;W;scale=1", provenance.Profile.Channels);
        }
        var day = DateOnly.FromDateTime(Start.DateTime);
        var outdoor = await store.OutdoorEfficiencyAsync(day, day.AddDays(1), default);
        Assert.Equal(profiles, outdoor.Sources.Count);
        Assert.Equal(energy.Modes[0].ElectricalKwh!.Value, outdoor.Classed.ElectricalKwh.GetValueOrDefault() + outdoor.Unclassified.ElectricalKwh.GetValueOrDefault(), 10);
        var comparison = await store.OutdoorComparisonAsync(day, day.AddDays(1), day, day.AddDays(1), default);
        Assert.Equal(profiles, comparison.Sources.Count);
        Assert.Equal(outdoor.Unclassified, comparison.A.Unclassified);
    }

    [Fact]
    public async Task MissingFrameMarkerHasNoSourceAndCannotFallBackToExtra()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(5, (i, values) => {
            Alternative(values, i < 2 ? 1 : i == 2 ? 1247992154968848 : 2);
            if (i == 2) { values.Remove("alternativeHeatpumpPower"); values.Remove("alternativeHeaterPower"); }
        });
        await Sql("CREATE TABLE ShellySamples(Id TEXT,Time INTEGER,Generation TEXT,DeviceId TEXT,Heater REAL,HeaterReceived INTEGER,Heatpump REAL,HeatpumpReceived INTEGER)");
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(120), new(0), default);
        Assert.Equal(2, result.Sources.Count);
        Assert.DoesNotContain(result.Sources, s => s.Generation == "1247992154968848");
        Assert.Equal(60, result.ValidSeconds);
        Assert.Equal(60, result.Exclusions.Single(e => e.Reason == "invalidPower").Seconds);
        var day = DateOnly.FromDateTime(Start.DateTime);
        var outdoor = await store.OutdoorEfficiencyAsync(day, day.AddDays(1), default);
        Assert.Equal(2, outdoor.Sources.Count);
        Assert.Equal(4000d * 60 / 3600000, outdoor.Incomplete.ThermalKwh!.Value, 10);
        Assert.Equal(4000d * 30 / 3600000, Assert.Single(outdoor.Days).UnassignedIncomplete!.ThermalKwh!.Value, 10);
    }

    [Fact]
    public async Task MoreThan64EmptyConfigurationsDoNotDisplaceLaterEnergy()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Seed(202, (i, values) => {
            Alternative(values, i < 100 ? i + 1 : 101);
            if (i < 100) values.Remove("alternativeHeatpumpPower");
            values["outsideTemperature"] = 1;
        });
        var result = await store.DiagnosticEfficiencyAsync(Start, Start.AddSeconds(6030), new(0), default);
        Assert.Equal(3030, result.ValidSeconds);
        Assert.Equal(101, result.Sources.Count);
        Assert.Equal(5, result.Modes[0].PerformanceFactor);
        Assert.DoesNotContain(result.Exclusions, e => e.Reason == "sourceLimit");
    }
}
