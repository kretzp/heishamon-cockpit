using Cockpit.Application;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Cockpit.Integration;

public sealed class SamplingPeriodTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cockpit-periods-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
    private SqliteHistoryStore Open(int seconds) => new(Path.Combine(folder, "history.db"), SourceKind.Simulator, new(seconds));
    private static Snapshot Frame(int offset, double value = 20) => new(1, Guid.NewGuid(), Start.AddSeconds(offset), true,
        Availability.Online, Quality.Valid,
        [new("flowTemperature", value, "°C", Quality.Valid, Start.AddSeconds(offset), null, false, null, SourceKind.Simulator),
         new("returnTemperature", value - 5, "°C", Quality.Valid, Start.AddSeconds(offset), null, false, null, SourceKind.Simulator),
         new("heatpumpState", 1, "enum", Quality.Valid, Start.AddSeconds(offset), null, false, null, SourceKind.Simulator)]);

    [Fact]
    public async Task IntervalChangesPreserveHistoricalCompletenessAndRawExportAcrossRestarts()
    {
        using (var history = Open(30))
        {
            await history.InitializeAsync(default);
            await history.CaptureAsync(Frame(0), true, default);
            await history.CaptureAsync(Frame(30), true, default);
        }
        using (var history = Open(60))
        {
            await history.InitializeAsync(default);
            await history.CaptureAsync(Frame(60, 40), true, default);
            await history.CaptureAsync(Frame(120, 40), true, default);
            var query = new HistoryQuery(["flowTemperature"], Start, Start.AddSeconds(180), 60);
            var points = Assert.Single((await history.QueryAsync(query, default)).Series).Points;
            Assert.Equal(new double?[] { 20, 40, 40 }, points.Select(p => p.Value));
            var pairs = await history.PairsAsync(query with { Keys = ["flowTemperature", "returnTemperature"] }, 10, default);
            Assert.All(pairs.Points, p => Assert.Equal(Quality.Valid, p.Quality));
            var states = await history.IntervalsAsync(query with { Keys = ["heatpumpState"] }, default);
            var interval = Assert.Single(Assert.Single(states.Series).Intervals);
            Assert.Equal(Start, interval.From);
            Assert.Equal(Start.AddSeconds(180), interval.To);
            Assert.Equal(5, (await history.ExportAsync(query, default)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
            // Historical fine-resolution requests remain valid after switching to a coarser raster.
            var old = await history.QueryAsync(query with { To = Start.AddSeconds(60), BucketSeconds = 30 }, default);
            Assert.All(old.Series[0].Points, p => Assert.Equal(20, p.Value));
        }
        using var reopened = Open(30);
        await reopened.InitializeAsync(default);
        await reopened.CaptureAsync(Frame(180), true, default);
        await reopened.CaptureAsync(Frame(210), true, default);
        var all = await reopened.QueryAsync(new(["flowTemperature"], Start, Start.AddSeconds(240), 60), default);
        Assert.Equal(new double?[] { 20, 40, 40, 20 }, all.Series[0].Points.Select(p => p.Value));
    }

    [Fact]
    public async Task CsvRowLimitChangesImmediatelyWithoutReopeningHistory()
    {
        var settings = new AppSettingsStore(Path.Combine(folder, "settings.json"), 700);
        settings.Save(settings.Read() with { CsvMaxRows = 1000 }, false);
        using var history = new SqliteHistoryStore(Path.Combine(folder, "history.db"), SourceKind.Simulator,
            new(), () => settings.Read().CsvMaxRows);
        await history.InitializeAsync(default);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(folder, "history.db")}"))
        {
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            command.CommandText = """
                WITH RECURSIVE n(x) AS (SELECT 0 UNION ALL SELECT x+1 FROM n WHERE x<1499)
                INSERT INTO Samples (Key,Time,Value,Quality,Retained)
                SELECT 'flowTemperature', $start+x*30, 20, 1, 0 FROM n;
                """;
            command.Parameters.AddWithValue("$start", Start.ToUnixTimeSeconds());
            await command.ExecuteNonQueryAsync();
        }
        var query = new HistoryQuery(["flowTemperature"], Start, Start.AddSeconds(1501 * 30), 30);
        Assert.Equal("export_too_large", (await Assert.ThrowsAsync<HistoryRequestException>(() => history.ExportAsync(query, default))).Code);
        settings.Save(settings.Read() with { CsvMaxRows = 1500 }, false);
        Assert.Equal(1500, history.CsvMaxRows);
        Assert.Equal(1501, (await history.ExportAsync(query, default)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => McpCsvExport.ReadAsync(history, query, default));
        settings.Save(settings.Read() with { CsvMaxRows = 1499 }, false);
        await Assert.ThrowsAsync<HistoryRequestException>(() => history.ExportAsync(query, default));
        // Validation completes before even the CSV header is exposed to HTTP.
        await using var rejected = history.ExportRowsAsync(query, default).GetAsyncEnumerator();
        await Assert.ThrowsAsync<HistoryRequestException>(async () => { await rejected.MoveNextAsync(); });
        settings.Save(settings.Read() with { CsvMaxRows = 1500 }, false);
        await using var stream = history.ExportRowsAsync(query, default).GetAsyncEnumerator();
        Assert.True(await stream.MoveNextAsync());
        await history.CaptureAsync(Frame(1500 * 30), true, default);
        var rows = 0;
        while (await stream.MoveNextAsync()) rows++;
        Assert.Equal(1500, rows);
    }

    [Fact]
    public async Task HttpDefaultsAndRawCsvRespectHistoricalRasterAfterSwitchToFinerInterval()
    {
        using (var history = Open(60))
        {
            await history.InitializeAsync(default);
            await history.CaptureAsync(Frame(0), true, default);
            await history.CaptureAsync(Frame(60), true, default);
        }
        var exportSettings = new AppSettingsStore(Path.Combine(folder, "settings.json"), 700);
        using var changed = new SqliteHistoryStore(Path.Combine(folder, "history.db"), SourceKind.Simulator,
            new(30), () => exportSettings.Read().CsvMaxRows);
        await changed.InitializeAsync(default);
        await changed.CaptureAsync(Frame(120), true, default);
        var telemetry = new TelemetryStore(SourceKind.Simulator, clock: new FixedClock(Start.AddSeconds(150)));
        using var worker = new HistoryWorker(changed, telemetry);
        await worker.StartAsync(default);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (worker.Status.State != "ready") await Task.Delay(20, timeout.Token);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton<IHistoryStore>(changed);
            builder.Services.AddSingleton(worker);
            await using var app = builder.Build();
            app.MapHistory();
            await app.StartAsync(timeout.Token);
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            var parameters = "?keys=flowTemperature&from=" + Uri.EscapeDataString(Start.ToString("O"))
                + "&to=" + Uri.EscapeDataString(Start.AddSeconds(120).ToString("O"));
            var result = await client.GetFromJsonAsync<JsonElement>("/api/v1/history" + parameters, timeout.Token);
            Assert.Equal(60, result.GetProperty("bucketSeconds").GetInt32());
            var csv = await client.GetStringAsync("/api/v1/export.csv" + parameters, timeout.Token);
            Assert.Equal(3, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Equal(csv, await McpCsvExport.ReadAsync(changed, new(["flowTemperature"], Start, Start.AddSeconds(120), 60), timeout.Token));
            // A raw export has no aggregation bucket, including an explicit obsolete one.
            Assert.Equal(csv, await client.GetStringAsync("/api/v1/export.csv" + parameters + "&bucketSeconds=30", timeout.Token));
            using (var connection = new SqliteConnection($"Data Source={Path.Combine(folder, "history.db")}"))
            {
                await connection.OpenAsync(timeout.Token);
                using var command = connection.CreateCommand();
                command.CommandText = """
                    WITH RECURSIVE n(x) AS (SELECT 0 UNION ALL SELECT x+1 FROM n WHERE x<1000)
                    INSERT INTO Samples (Key,Time,Value,Quality,Retained)
                    SELECT 'flowTemperature', $start+300+x*30, 20, 1, 0 FROM n;
                    """;
                command.Parameters.AddWithValue("$start", Start.ToUnixTimeSeconds());
                await command.ExecuteNonQueryAsync(timeout.Token);
            }
            exportSettings.Save(exportSettings.Read() with { CsvMaxRows = 1000 }, false);
            var largeParameters = "?keys=flowTemperature&from=" + Uri.EscapeDataString(Start.ToString("O"))
                + "&to=" + Uri.EscapeDataString(Start.AddDays(1).ToString("O"));
            using var rejected = await client.GetAsync("/api/v1/export.csv" + largeParameters, timeout.Token);
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType!.MediaType);
            Assert.Equal("export_too_large", (await rejected.Content.ReadFromJsonAsync<JsonElement>(timeout.Token)).GetProperty("errorCode").GetString());
            exportSettings.Save(exportSettings.Read() with { CsvMaxRows = 100_000_000 }, false);
            var storage = await client.GetFromJsonAsync<JsonElement>("/api/v1/storage", timeout.Token);
            Assert.Equal(100_000_000, storage.GetProperty("csvMaxRows").GetInt32());
            using var allowed = await client.GetAsync("/api/v1/export.csv" + largeParameters, timeout.Token);
            Assert.Equal(System.Net.HttpStatusCode.OK, allowed.StatusCode);
            Assert.Equal("text/csv", allowed.Content.Headers.ContentType!.MediaType);
            await app.StopAsync(timeout.Token);
        }
        finally { await worker.StopAsync(default); }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task LegacyMigrationPreservesSamplesAndOriginalInterval()
    {
        Directory.CreateDirectory(folder);
        var options = new DbContextOptionsBuilder<HistoryDb>().UseSqlite($"Data Source={Path.Combine(folder, "history.db")}").Options;
        await using (var db = new HistoryDb(options))
        {
            var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            await migrator.MigrateAsync("20261127171212_DailyEnergy");
            await db.Database.ExecuteSqlRawAsync("INSERT INTO Metadata (Id,Source,SampleSeconds) VALUES (1,'Simulator',30)");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Samples (Key,Time,Value,Quality,Retained) VALUES ('flowTemperature',{Start.ToUnixTimeSeconds()},20,1,0)");
        }
        using var migrated = Open(60);
        await migrated.InitializeAsync(default);
        Assert.Equal(new SamplingPeriod(0, 30), Assert.Single(migrated.SamplingPeriods));
        var result = await migrated.QueryAsync(new(["flowTemperature"], Start, Start.AddSeconds(30), 30), default);
        Assert.Equal(20, Assert.Single(result.Series[0].Points).Value);
        await migrated.CaptureAsync(Frame(60), true, default);
        Assert.Equal(2, migrated.SamplingPeriods.Count);
        Assert.Equal(60, migrated.SamplingPeriods[1].SampleSeconds);
        using var connection = new SqliteConnection($"Data Source={Path.Combine(folder, "history.db")}");
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Samples WHERE Key='flowTemperature'";
        Assert.Equal(2L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task EnergyAndCopUseHistoricalIntervalsWithoutBridgingMissingSamples()
    {
        Snapshot Power(int offset) => Frame(offset) with { Values = new Dictionary<string, double> {
            ["heatPowerConsumption"] = 1000, ["coolPowerConsumption"] = 0, ["dhwPowerConsumption"] = 0,
            ["heatPowerProduction"] = 4000, ["dhwPowerProduction"] = 0,
            ["heatpumpState"] = 1, ["compressorFrequency"] = 40, ["defrostState"] = 0,
            ["internalHeaterState"] = 0, ["operatingMode"] = 0, ["threeWayValveState"] = 0
        }.Select(kv => new TelemetryValue(kv.Key, kv.Value, "", Quality.Valid,
            Start.AddSeconds(offset), null, false, null, SourceKind.Simulator)).ToArray() };
        using (var history = Open(30))
        {
            await history.InitializeAsync(default);
            await history.CaptureAsync(Power(0), true, default);
            await history.CaptureAsync(Power(30), true, default);
        }
        using var changed = Open(60);
        await changed.InitializeAsync(default);
        await changed.CaptureAsync(Power(60), true, default);
        await changed.CaptureAsync(Power(120), true, default);
        await changed.CaptureAsync(Power(240), true, default); // Missing slot at 180.
        await changed.CaptureAsync(Power(300), true, default);
        var query = new HistoryQuery(["heatPowerConsumption"], Start, Start.AddSeconds(300), 60);
        var cop = await changed.CopAsync(query, 5, new(), default);
        Assert.Equal(180, cop.ValidSeconds);
        Assert.Equal(4, cop.EnergyRatio);
        var energy = await changed.EnergyAsync(2026, 10, Start.AddSeconds(300), default);
        var day = energy.Days.Single(d => d.Date == "2026-01-01");
        Assert.Equal(180, day.ValidSeconds);
        Assert.Equal(1000d * 180 / 3600000, day.Kwh!.Value, 9);
    }

    [Fact]
    public async Task MixedRasterMeansAreTimeWeightedAndUnchangedRestartAddsNoPeriod()
    {
        using (var history = Open(30))
        {
            await history.InitializeAsync(default);
            await history.CaptureAsync(Frame(0, 10), true, default);
            await history.CaptureAsync(Frame(30, 10), true, default);
        }
        using (var history = Open(60))
        {
            await history.InitializeAsync(default);
            await history.CaptureAsync(Frame(60, 40), true, default);
        }
        using var reopened = Open(60);
        await reopened.InitializeAsync(default);
        await reopened.CaptureAsync(Frame(120, 40), true, default);
        Assert.Equal(2, reopened.SamplingPeriods.Count);
        var query = new HistoryQuery(["flowTemperature"], Start, Start.AddSeconds(120), 120);
        var point = Assert.Single((await reopened.QueryAsync(query, default)).Series[0].Points);
        Assert.Equal(25, point.Value);
        var pair = Assert.Single((await reopened.PairsAsync(query with { Keys = ["flowTemperature", "returnTemperature"] }, 10, default)).Points);
        Assert.Equal(25, pair.Flow);
        Assert.Equal(20, pair.Return);
        var invalid = await Assert.ThrowsAsync<HistoryRequestException>(() => reopened.QueryAsync(query with { BucketSeconds = 90 }, default));
        Assert.Equal("invalid_bucket", invalid.Code);
    }

    [Fact]
    public async Task ChangingRasterDoesNotBackdateSamplesOrConcealMissingSlots()
    {
        using (var history = Open(30))
        {
            await history.InitializeAsync(default);
            await history.CaptureAsync(Frame(90), true, default);
        }
        using var changed = Open(60);
        await changed.InitializeAsync(default);
        await changed.CaptureAsync(Frame(95, 99), true, default);
        await changed.CaptureAsync(Frame(120, 40), true, default);
        await changed.CaptureAsync(Frame(240, 40), true, default);
        var result = await changed.QueryAsync(new(["flowTemperature"], Start.AddSeconds(60), Start.AddSeconds(300), 60), default);
        Assert.Equal(new double?[] { null, 40, null, 40 }, result.Series[0].Points.Select(p => p.Value));
        var csv = await changed.ExportAsync(new(["flowTemperature"], Start, Start.AddSeconds(300), 60), default);
        Assert.DoesNotContain(";99;", csv);
    }

    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}
