using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Cockpit.Integration;

public sealed class CycleHistoryTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cockpit-cycles-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RecordedDefrostRestartsAreVisibleButExcludedFromCyclingWarnings()
    {
        var path = Path.Combine(folder, "defrost-starts.db");
        using var store = new SqliteHistoryStore(path, SourceKind.Simulator, new());
        await store.InitializeAsync(default);
        var start = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        await using var db = new SqliteConnection($"Data Source={path}"); await db.OpenAsync();
        using var command = db.CreateCommand();
        command.CommandText = """
            WITH RECURSIVE slots(i) AS (SELECT 0 UNION ALL SELECT i+1 FROM slots WHERE i<18),
            keys(k) AS (VALUES ('compressorFrequency'),('defrostState'),('operatingMode'),('threeWayValveState'))
            INSERT INTO Samples(Key,Time,Value,Quality,Received,Retained)
            SELECT k,$start+i*30,CASE k
                WHEN 'compressorFrequency' THEN CASE WHEN i%3=0 THEN 0 ELSE 35 END
                WHEN 'defrostState' THEN CASE WHEN i%6 BETWEEN 1 AND 4 THEN 1 ELSE 0 END
                WHEN 'operatingMode' THEN 4 ELSE 0 END,1,($start+i*30)*1000,0
            FROM slots CROSS JOIN keys;
            """;
        command.Parameters.AddWithValue("$start", start.ToUnixTimeSeconds());
        await command.ExecuteNonQueryAsync();
        var result = await store.CyclesAsync(start, start.AddSeconds(541), default);
        Assert.Equal(6, result.Starts); Assert.Equal(6, result.DefrostStarts);
        Assert.Equal(360, result.RunSeconds); Assert.Equal(6, result.CompleteRuns);
        Assert.Equal(0, result.ShortCycling.EvaluatedStarts); Assert.Equal(6, result.ShortCycling.ExcludedDefrostRuns);
        Assert.Equal(0, result.ShortCycling.EligibleRuns); Assert.Equal(0, result.ShortCycling.ShortRuns);
        Assert.Equal(0, result.ShortCycling.AssessmentCriticalRuns); Assert.Equal(0, result.ShortCycling.MaxStartsPerHour);
        Assert.Equal("notAssessable", result.ShortCycling.Status);
        Assert.All(result.RecentRuns, run => { Assert.True(run.DefrostRelatedStart); Assert.False(run.Short); });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(7)]
    public async Task HistoricalCoolingIncludesAndSeparatelyReportsDerivedValveInterval(int mode)
    {
        var path = Path.Combine(folder, "cooling.db");
        using var store = new SqliteHistoryStore(path, SourceKind.Simulator, new());
        await store.InitializeAsync(default);
        var start = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        await using var db = new SqliteConnection($"Data Source={path}"); await db.OpenAsync();
        using var command = db.CreateCommand();
        command.CommandText = """
            WITH slots(i) AS (VALUES (0),(1),(2),(3),(4)),
            keys(k) AS (VALUES ('compressorFrequency'),('defrostState'),('operatingMode'),('threeWayValveState'))
            INSERT INTO Samples(Key,Time,Value,Quality,Received,Retained)
            SELECT k,$start+i*30,CASE k WHEN 'compressorFrequency' THEN CASE WHEN i BETWEEN 1 AND 3 THEN 35 ELSE 0 END
                WHEN 'operatingMode' THEN $mode ELSE 0 END,
                CASE WHEN k='threeWayValveState' AND i=2 THEN 2 ELSE 1 END,($start+i*30)*1000-600000,0
            FROM slots CROSS JOIN keys;
            """;
        command.Parameters.AddWithValue("$start", start.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$mode", mode); await command.ExecuteNonQueryAsync();
        var result = await store.CyclesAsync(start, start.AddMinutes(2).AddSeconds(1), default);
        Assert.Equal(1, result.CoolingStarts); Assert.Equal(90, result.CoolingSeconds);
        Assert.Equal(30, result.DerivedCoolingSeconds);
        Assert.Equal(result.RunSeconds, result.CoolingSeconds);
        Assert.Equal(0, result.UnknownOperatingSeconds); Assert.Equal(0, result.UnknownCompressorSeconds);
        var run = Assert.Single(result.RecentRuns);
        Assert.Equal("cooling", run.Kind); Assert.Equal(60, run.CoolingSeconds); Assert.Equal(30, run.UnknownSeconds);
        Assert.Equal(1, result.ShortCycling.EligibleRuns);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordedValidHistoryIgnoresReceiptAgeAndRestartEventsButNotRetainedGaps(bool restart)
    {
        var path = Path.Combine(folder, "cycles.db");
        using var store = new SqliteHistoryStore(path, SourceKind.Simulator, new());
        await store.InitializeAsync(default);
        var start = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        await using (var db = new SqliteConnection($"Data Source={path}"))
        {
            await db.OpenAsync();
            await using var command = db.CreateCommand();
            command.CommandText = """
                INSERT INTO Samples(Key,Time,Value,Quality,Received,Retained)
                VALUES ($key,$time,$value,1,$received,$retained)
                """;
            foreach (var name in new[] { "$key", "$time", "$value", "$received", "$retained" })
                command.Parameters.AddWithValue(name, 0);
            for (var i = 0; i <= 8; i++)
            {
                var time = start.AddSeconds(i * 30).ToUnixTimeSeconds();
                foreach (var (key, value) in new (string, int)[] {
                    ("compressorFrequency", i is 0 or 8 ? 0 : 35), ("defrostState", i is 2 or 3 ? 1 : 0),
                    ("operatingMode", 4), ("threeWayValveState", 0) })
                {
                    var frequency = key == "compressorFrequency";
                    command.Parameters["$key"].Value = key;
                    command.Parameters["$time"].Value = time;
                    command.Parameters["$value"].Value = value;
                    command.Parameters["$received"].Value = (time - (i == 6 && frequency ? 121 : 0)) * 1000;
                    command.Parameters["$retained"].Value = i == 5 && frequency ? 1 : 0;
                    await command.ExecuteNonQueryAsync();
                }
            }
            if (restart)
            {
                command.Parameters.Clear();
                command.CommandText = "INSERT INTO Events(Time,Kind,Key,Message) VALUES ($time,'system','recorder','start')";
                command.Parameters.AddWithValue("$time", start.AddSeconds(31).ToUnixTimeSeconds());
                await command.ExecuteNonQueryAsync();
            }
        }

        var result = await store.CyclesAsync(start, start.AddMinutes(4).AddSeconds(1), default);
        Assert.Equal(1, result.Starts);
        Assert.Equal(1, result.Defrosts);
        Assert.Equal(60, result.DefrostRunSeconds);
        Assert.Equal(60, result.DefrostSeconds);
        Assert.Equal(210, result.RunSeconds);
        Assert.Equal(30, result.EstimatedRuntimeSeconds);
        Assert.Equal(30, result.UnknownCompressorSeconds);
        Assert.Equal(1, result.CompleteRuns);
        Assert.Equal(1, result.ShortCycling.EligibleRuns);
        Assert.Equal(1, result.ShortCycling.ShortRuns);
        Assert.Equal("partialData", result.ShortCycling.Status);
        Assert.False(Assert.Single(result.RecentRuns).Uncertain);
    }

    [Fact]
    public async Task EligibleRunsUseConfiguredThresholdWithoutChangingRecordedData()
    {
        var path = Path.Combine(folder, "heating.db");
        using var store = new SqliteHistoryStore(path, SourceKind.Simulator, new());
        await store.InitializeAsync(default);
        var start = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        await using var db = new SqliteConnection($"Data Source={path}");
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = """
            WITH RECURSIVE slots(i) AS (SELECT 0 UNION ALL SELECT i+1 FROM slots WHERE i<42),
            keys(k) AS (VALUES ('compressorFrequency'),('defrostState'),('operatingMode'),('threeWayValveState'))
            INSERT INTO Samples(Key,Time,Value,Quality,Received,Retained)
            SELECT k,$start+i*30,CASE k
                WHEN 'compressorFrequency' THEN CASE WHEN i BETWEEN 1 AND 10 OR i BETWEEN 12 AND 41 THEN 35 ELSE 0 END
                WHEN 'operatingMode' THEN 4 ELSE 0 END,1,($start+i*30)*1000,0 FROM slots CROSS JOIN keys;
            """;
        command.Parameters.AddWithValue("$start", start.ToUnixTimeSeconds());
        await command.ExecuteNonQueryAsync();
        command.CommandText = "UPDATE Samples SET Received=Received-600000";
        await command.ExecuteNonQueryAsync();
        command.CommandText = "INSERT INTO Events(Time,Kind,Key,Message) VALUES ($start+31,'system','recorder','start')";
        await command.ExecuteNonQueryAsync();
        var result = await store.CyclesAsync(start, start.AddMinutes(21).AddSeconds(1), default);
        Assert.Equal(2, result.ShortCycling.EligibleRuns);
        Assert.Equal(1, result.ShortCycling.ShortRuns);
        Assert.Equal("observedShortRuns", result.ShortCycling.Status);
        Assert.Equal(1261, result.ShortCycling.CoveredSeconds);
        Assert.Equal(new long[] { 300, 900 }, result.RecentRuns.Select(r => r.To - r.From));
        var lower = await store.CyclesAsync(start, start.AddMinutes(21).AddSeconds(1), default, 5);
        Assert.Equal(0, lower.ShortCycling.ShortRuns);
        Assert.Equal("noShortRuns", lower.ShortCycling.Status);
        command.CommandText = "SELECT COUNT(*) FROM Samples";
        Assert.Equal(172L, await command.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public async Task InvalidMinimumRunTimeIsRejected(int minutes)
    {
        using var store = new SqliteHistoryStore(Path.Combine(folder, "invalid.db"), SourceKind.Simulator, new());
        await store.InitializeAsync(default);
        var from = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        await Assert.ThrowsAsync<Cockpit.Application.HistoryRequestException>(() => store.CyclesAsync(from, from.AddHours(1), default, minutes));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }
}
