using System.Text.Json;
using System.Text.Json.Nodes;
using Cockpit.Application;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests
{
    private SqliteHistoryStore Raw() => new(Database, SourceKind.Simulator, new(), diagnosticCache: false);
    private static void SameCalculation(object expected, object actual) => SameNode(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual));
    private static void SameNode(JsonNode? expected, JsonNode? actual)
    {
        if (expected is JsonObject a && actual is JsonObject b) {
            foreach (var (key, value) in a) if (key != "Cache") { Assert.True(b.ContainsKey(key), key); SameNode(value, b[key]); }
        }
        else if (expected is JsonArray aa && actual is JsonArray bb) {
            Assert.Equal(aa.Count, bb.Count);
            for (var i = 0; i < aa.Count; i++) SameNode(aa[i], bb[i]);
        }
        else if (expected is JsonValue av && actual is JsonValue bv && av.TryGetValue<double>(out var x) && bv.TryGetValue<double>(out var y))
            Assert.True(Math.Abs(x - y) <= 1e-8 + Math.Abs(x) * 1e-12, $"{x} != {y}");
        else Assert.Equal(expected?.ToJsonString(), actual?.ToJsonString());
    }

    [Theory]
    [InlineData("2026-03-28")]
    [InlineData("2026-10-24")]
    public async Task CachedDaysMatchRawAcrossDstSourcesWeatherAndIndependentFlow(string date)
    {
        using var store = Open(); await store.InitializeAsync(default);
        var day = DateOnly.Parse(date); var from = EnergyCalendar.Midnight(day); var to = EnergyCalendar.Midnight(day.AddDays(3));
        var count = (int)(to - from).TotalSeconds / 30 + 15;
        await Seed(count, (i, v) => {
            Alternative(v, i < count / 2 ? 1 : 2, heater: i % 23 == 0 ? 150 : 0);
            v["outsideTemperature"] = i % 250 < 100 ? 1 : 4;
            v["flowTemperature"] = 31 + i % 3; v["mainTargetTemperature"] = 30;
            if (i % 201 < 10) { v["threeWayValveState"] = 1; v["dhwPowerProduction"] = 3000; }
            if (i % 199 == 100) v["defrostState"] = 1;
            if (i % 211 == 110) v.Remove("alternativeHeaterPower");
            if (i % 223 == 120) v.Remove("compressorFrequency");
        }, from);
        // Context-only readings must not create period or outdoor power pairs.
        await Sql($"INSERT INTO Samples(Key,Time,Value,Quality,Retained) VALUES('flowTemperature',{from.ToUnixTimeSeconds()+15},36,1,0),('outsideTemperature',{from.ToUnixTimeSeconds()+17},5,1,0)");
        using var raw = Raw();
        var expected = await raw.DiagnosticEfficiencyAsync(from, to, new(.5), default);
        var cold = await store.DiagnosticEfficiencyAsync(from, to, new(.5), default);
        SameCalculation(expected, cold); Assert.Equal(3, cold.Cache!.BuiltDays);
        var warm = await store.DiagnosticEfficiencyAsync(from, to, new(.5), default);
        SameCalculation(expected, warm); Assert.Equal(3, warm.Cache!.HitDays);
        SameCalculation(await raw.DiagnosticEfficiencyAsync(from, to, new(0), default), await store.DiagnosticEfficiencyAsync(from, to, new(0), default));
        var expectedOutdoor = await raw.OutdoorComparisonAsync(day, day.AddDays(3), day.AddDays(1), day.AddDays(3), default);
        var coldOutdoor = await store.OutdoorComparisonAsync(day, day.AddDays(3), day.AddDays(1), day.AddDays(3), default);
        SameCalculation(expectedOutdoor, coldOutdoor);
        var warmOutdoor = await store.OutdoorComparisonAsync(day, day.AddDays(3), day.AddDays(1), day.AddDays(3), default);
        SameCalculation(expectedOutdoor, warmOutdoor); Assert.Equal(3, warmOutdoor.A.Cache!.HitDays);
        SameCalculation(await raw.OutdoorEfficiencyAsync(day, day.AddDays(3), default), await store.OutdoorEfficiencyAsync(day, day.AddDays(3), default));
        // UTC partial boundary days remain raw fragments, enclosed days use cache.
        var partial = await store.DiagnosticEfficiencyAsync(from.AddSeconds(15), to.AddSeconds(-15), new(0), default);
        SameCalculation(await raw.DiagnosticEfficiencyAsync(from.AddSeconds(15), to.AddSeconds(-15), new(0), default), partial);
        Assert.Equal(1, partial.Cache!.HitDays); Assert.Equal(2, partial.Cache.UncachedFragments);
    }

    [Theory]
    [InlineData("update")]
    [InlineData("delete")]
    [InlineData("retained")]
    [InlineData("sampling")]
    [InlineData("payload")]
    [InlineData("trigger")]
    public async Task CacheNeverReusesCorrectedDeletedOrUntrackedInputs(string change)
    {
        using var store = Open(); await store.InitializeAsync(default);
        var day = new DateOnly(2026,1,1); var from = EnergyCalendar.Midnight(day); var to = from.AddDays(2);
        await Seed(5775, (_, v) => { Alternative(v); v["outsideTemperature"] = 2; v["flowTemperature"] = 32; v["mainTargetTemperature"] = 30; }, from);
        await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        Assert.Equal(2, (await store.DiagnosticEfficiencyAsync(from, to, new(0), default)).Cache!.HitDays);
        var at = from.AddHours(12).ToUnixTimeSeconds();
        await Sql(change switch {
            "delete" => $"DELETE FROM Samples WHERE Time={at}",
            "retained" => $"UPDATE Samples SET Retained=1 WHERE Time={at} AND Key='heatPowerProduction'",
            "sampling" => $"INSERT INTO SamplingPeriods VALUES({at},60)",
            "payload" => "UPDATE DiagnosticDays SET Payload='{}'",
            "trigger" => "DROP TRIGGER DiagnosticRevision_Samples_UPDATE",
            _ => $"UPDATE Samples SET Value=4500 WHERE Time={at} AND Key='heatPowerProduction'"
        });
        using var raw = Raw();
        var result = await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        SameCalculation(await raw.DiagnosticEfficiencyAsync(from, to, new(0), default), result);
        if (change == "trigger") Assert.Null(result.Cache);
        else Assert.True(result.Cache!.HitDays < 2);
    }

    [Fact]
    public async Task NewEarlierSourceMarkerInvalidatesPreviouslyLegacyDays()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var day = new DateOnly(2026,1,1); var from = EnergyCalendar.Midnight(day); var to = from.AddDays(1);
        await Seed(2900, start: from);
        await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        Assert.Equal(1, (await store.DiagnosticEfficiencyAsync(from, to, new(0), default)).Cache!.HitDays);
        await Sql($"INSERT INTO Samples(Key,Time,Value,Quality,Retained) VALUES('alternativePowerEnabled',{from.AddDays(-10).ToUnixTimeSeconds()},1,1,0)");
        using var raw = Raw();
        var changed = await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        SameCalculation(await raw.DiagnosticEfficiencyAsync(from, to, new(0), default), changed);
        Assert.Equal(1,changed.Cache!.BuiltDays); Assert.Equal(0,changed.ValidSeconds);
    }

    [Fact]
    public async Task RetentionDropsExpiredCacheBeforeItsRevisionTombstones()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var from = EnergyCalendar.Midnight(new(2026,1,1));
        await Seed(2900, (_,v) => Alternative(v), from);
        await store.DiagnosticEfficiencyAsync(from, from.AddDays(1), new(0), default);
        Assert.Equal(1, (await store.DiagnosticEfficiencyAsync(from, from.AddDays(1), new(0), default)).Cache!.HitDays);
        await store.PruneAsync(from.AddDays(704), default);
        await using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Database}"); await db.OpenAsync();
        using var c = db.CreateCommand(); c.CommandText = "SELECT COUNT(*) FROM DiagnosticDays";
        Assert.Equal(0L, (long)(await c.ExecuteScalarAsync())!);
        c.CommandText = "SELECT COUNT(*) FROM DiagnosticDataset";
        Assert.Equal(1L,(long)(await c.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task RetentionFenceRejectsAnExpiredEntrySavedAfterPrune()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var from = EnergyCalendar.Midnight(new(2026,1,1)); var to = from.AddDays(1);
        await Seed(2900, start: from);
        await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        await using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Database}"); await db.OpenAsync();
        using var c = db.CreateCommand();
        c.CommandText = "SELECT Date,Kind,Stamp,Payload,Hash FROM DiagnosticDays LIMIT 1";
        string[] old;
        await using (var reader = await c.ExecuteReaderAsync()) {
            Assert.True(await reader.ReadAsync()); old = Enumerable.Range(0,5).Select(reader.GetString).ToArray();
        }
        await store.PruneAsync(from.AddDays(704), default);
        // Emulate an old reader restoring its pending result after the pruning
        // writer finishes. Lookup must remain fenced even against this row.
        c.CommandText = "INSERT INTO DiagnosticDays VALUES($date,$kind,$stamp,$payload,$hash)";
        foreach (var (name,i) in new[] { ("$date",0),("$kind",1),("$stamp",2),("$payload",3),("$hash",4) }) c.Parameters.AddWithValue(name,old[i]);
        await c.ExecuteNonQueryAsync();
        using var raw = Raw();
        var actual = await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        SameCalculation(await raw.DiagnosticEfficiencyAsync(from, to, new(0), default), actual);
        Assert.Equal(0,actual.Cache!.HitDays); Assert.Equal(0,actual.Cache.BuiltDays); Assert.Equal(1,actual.Cache.UncachedFragments);
    }

    [Fact]
    public async Task OrdinaryLaterRecordingKeepsOldCacheAndClearingKeepsDatasetIdentity()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var day = new DateOnly(2026,1,1); var from = EnergyCalendar.Midnight(day); var to = from.AddDays(1);
        await Seed(2900, (_, v) => Alternative(v), from);
        var original = await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        await Seed(2, (_, v) => Alternative(v), from.AddDays(5));
        Assert.Equal(1, (await store.DiagnosticEfficiencyAsync(from, to, new(0), default)).Cache!.HitDays);
        await store.ClearDiagnosticCacheAsync(default);
        var rebuilt = await store.DiagnosticEfficiencyAsync(from, to, new(0), default);
        SameCalculation(original, rebuilt); Assert.Equal(1, rebuilt.Cache!.BuiltDays);
    }

    [Fact]
    public async Task DefrostOriginAfterLongMidnightOutageIsIndependentOfWindowAndCacheChunk()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var day = new DateOnly(2026,1,1); var from = EnergyCalendar.Midnight(day);
        await Seed(5800, (i,v) => {
            Alternative(v); v["dhwPowerProduction"] = 2500; v["outsideTemperature"] = 1;
            if (i is >= 2850 and < 2910) { v.Remove("compressorFrequency"); v["threeWayValveState"] = 1; }
            if (i >= 2910) { v["defrostState"] = 1; v["threeWayValveState"] = 0; }
        }, from);
        using var raw = Raw();
        var expected = await raw.DiagnosticEfficiencyAsync(from, from.AddDays(2), new(0), default);
        var cold = await store.DiagnosticEfficiencyAsync(from, from.AddDays(2), new(0), default);
        SameCalculation(expected, cold);
        Assert.Equal(0, cold.Modes[1].ValidSeconds);
        var inner = await store.DiagnosticEfficiencyAsync(from.AddDays(1), from.AddDays(2), new(0), default);
        SameCalculation(await raw.DiagnosticEfficiencyAsync(from.AddDays(1), from.AddDays(2), new(0), default), inner);
        Assert.Equal(0, inner.Modes[1].ValidSeconds);
        // A correction to an older raw seed invalidates the dependent next day.
        await Sql($"UPDATE Samples SET Value=1 WHERE Key='threeWayValveState' AND Time={from.AddSeconds(2849*30).ToUnixTimeSeconds()}");
        var changed = await store.DiagnosticEfficiencyAsync(from.AddDays(1), from.AddDays(2), new(0), default);
        SameCalculation(await raw.DiagnosticEfficiencyAsync(from.AddDays(1), from.AddDays(2), new(0), default), changed);
        Assert.Equal(1, changed.Cache!.BuiltDays);
        Assert.True(changed.Modes[1].ValidSeconds > 0);
    }
}
