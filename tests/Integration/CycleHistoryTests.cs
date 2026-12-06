using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Cockpit.Integration;

public sealed class CycleHistoryTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cockpit-cycles-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawHistoryDoesNotBridgeInvalidSamplesOrAnAdjacentRestartSlot(bool restart)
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

        var result = await store.CyclesAsync(start, start.AddMinutes(4), default);
        Assert.Equal(restart ? 0 : 1, result.Starts);
        Assert.Equal(restart ? 0 : 1, result.Defrosts);
        Assert.Equal(60, result.DefrostRunSeconds);
        Assert.Equal(60, result.DefrostSeconds);
        Assert.Equal(restart ? 90 : 120, result.RunSeconds);
        Assert.Equal(restart ? 150 : 90, result.UnknownCompressorSeconds);
        Assert.Equal(0, result.CompleteRuns);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }
}
