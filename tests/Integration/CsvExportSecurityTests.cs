using System.Text;
using Cockpit.Application;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cockpit.Integration;

public sealed class CsvExportSecurityTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "csv-security-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
    private static HistoryQuery Query => new(["flowTemperature"], Start, Start.AddSeconds(60000), 30);
    private async Task<SqliteHistoryStore> Seed()
    {
        var path = Path.Combine(directory, "history.db");
        var store = new SqliteHistoryStore(path, SourceKind.Simulator, new()); await store.InitializeAsync(default);
        await using var db = new SqliteConnection($"Data Source={path}"); await db.OpenAsync();
        using var c = db.CreateCommand();
        c.CommandText = "WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i+1 FROM n WHERE i<1999) INSERT INTO Samples(Key,Time,Value,Quality,Received,Retained) SELECT 'flowTemperature',$from+i*30,20,1,($from+i*30)*1000,0 FROM n";
        c.Parameters.AddWithValue("$from", Start.ToUnixTimeSeconds()); await c.ExecuteNonQueryAsync();
        return store;
    }
    private sealed class Lifetime : IHttpRequestLifetimeFeature
    {
        public CancellationToken RequestAborted { get; set; }
        public bool Aborted { get; private set; }
        public void Abort() => Aborted = true;
    }
    private sealed class BlockedStream : MemoryStream
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // Deliberately ignore cancellation: the result must stop awaiting a slow
        // transport and release its suspended SQLite iterator even in this case.
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token = default) {
            Entered.TrySetResult(); return new(Released.Task);
        }
    }
    private static DefaultHttpContext Context(Stream stream, Lifetime? lifetime = null)
    {
        var c = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        if (lifetime is not null) c.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        c.Response.Body = stream; return c;
    }

    [Fact]
    public async Task SuspendedExportCannotTakeTheHistoryPoolAndAdditionalExportsDoNotQueue()
    {
        using var store = await Seed();
        await using var held = store.ExportRowsAsync(Query, default).GetAsyncEnumerator(); Assert.True(await held.MoveNextAsync());
        await using var second = store.ExportRowsAsync(Query, default).GetAsyncEnumerator();
        var error = await Assert.ThrowsAsync<HistoryRequestException>(() => second.MoveNextAsync().AsTask());
        Assert.Equal("export_busy", error.Code);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await Task.WhenAll(store.QueryAsync(Query, timeout.Token), store.EventsAsync(null, null, timeout.Token));
        var context = Context(new MemoryStream()); await new CsvExportResult(store, Query).ExecuteAsync(context);
        Assert.Equal(429, context.Response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SlowClientDeadlineOrDisconnectReleasesTheSnapshotAndAbortsWithoutDisposalFlush(bool disconnect)
    {
        using var store = await Seed(); using var blocked = new BlockedStream(); using var cancel = new CancellationTokenSource();
        var lifetime = new Lifetime { RequestAborted = cancel.Token }; var context = Context(blocked, lifetime);
        var result = new CsvExportResult(store, Query, disconnect ? TimeSpan.FromSeconds(10) : TimeSpan.FromSeconds(2));
        try {
            var execution = result.ExecuteAsync(context);
            await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (disconnect) cancel.Cancel();
            await execution.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(lifetime.Aborted);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await using var next = store.ExportRowsAsync(Query, timeout.Token).GetAsyncEnumerator(); Assert.True(await next.MoveNextAsync());
            await Task.WhenAll(store.QueryAsync(Query, timeout.Token), store.EventsAsync(null, null, timeout.Token));
            // A released read transaction permits a truncate checkpoint while
            // the next iterator is closed; the stalled transport owns no lease.
            await next.DisposeAsync();
            await using var db = new SqliteConnection($"Data Source={Path.Combine(directory, "history.db")}"); await db.OpenAsync(timeout.Token);
            using var check = db.CreateCommand(); check.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            await using var row = await check.ExecuteReaderAsync(timeout.Token); Assert.True(await row.ReadAsync(timeout.Token)); Assert.Equal(0, row.GetInt32(0));
        }
        finally { blocked.Released.TrySetResult(); }
    }

    [Fact]
    public async Task SuccessfulCsvKeepsItsExactEncodingAndPreCancelledRequestDoesNotStartDownload()
    {
        using var store = await Seed();
        var expected = await store.ExportAsync(Query, default);
        using var body = new MemoryStream(); var context = Context(body);
        await new CsvExportResult(store, Query).ExecuteAsync(context);
        Assert.Equal(expected, Encoding.UTF8.GetString(body.ToArray()));
        Assert.Equal("text/csv; charset=utf-8", context.Response.ContentType);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        var rejected = Context(new MemoryStream(), new Lifetime { RequestAborted = cancelled.Token });
        await new CsvExportResult(store, Query).ExecuteAsync(rejected); Assert.Equal(499, rejected.Response.StatusCode);
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}
