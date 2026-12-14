using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cockpit.Domain;
using Cockpit.Application;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    private sealed class RawDiagnosticProgress(long from, long to, IProgress<DiagnosticProgress>? target)
    {
        private readonly CachePart[] parts = DiagnosticParts(from, to);
        private int completed;
        public void Observe(long time) {
            var previous = completed;
            while (completed < parts.Length && parts[completed].To <= time) completed++;
            if (completed != previous) target?.Report(new(completed, parts.Length, "processing"));
        }
    }
    private const int MaximumCachePayload = 2 * 1024 * 1024;
    private sealed record DayPayload(DiagnosticPeriodState? Period, DiagnosticOutdoorState? Outdoor);
    private sealed class CachePart(string date, long from, long to, bool whole)
    {
        public string Date { get; } = date;
        public long From { get; } = from;
        public long To { get; } = to;
        public bool Whole { get; } = whole;
        public string? Stamp { get; set; }
        public DayPayload? State { get; set; }
        public bool Hit { get; set; }
    }
    private sealed record CacheWrite(string Date, string Kind, string Stamp, string Payload, string Hash);
    private sealed record DayPlan(IReadOnlyList<CachePart> Parts, DiagnosticCacheUsage Usage, IReadOnlyList<CacheWrite> Pending);
    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static CachePart[] DiagnosticParts(long from, long to)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(from), EnergyCalendar.Berlin).DateTime);
        var parts = new List<CachePart>();
        while (EnergyCalendar.Midnight(date).ToUnixTimeSeconds() < to) {
            var start = EnergyCalendar.Midnight(date).ToUnixTimeSeconds(); var end = EnergyCalendar.Midnight(date.AddDays(1)).ToUnixTimeSeconds();
            parts.Add(new(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Math.Max(from, start), Math.Min(to, end), from <= start && to >= end));
            date = date.AddDays(1);
        }
        return parts.ToArray();
    }
    private static async Task<SamplingTimeline> DiagnosticSchedule(HistoryDb db, CancellationToken token)
    {
        var periods = await db.SamplingPeriods.AsNoTracking().OrderBy(p => p.From).ToArrayAsync(token);
        return new(periods.Select(p => new SamplingPeriod(p.From, p.SampleSeconds)).ToArray());
    }
    private static async Task<string> CacheContext(HistoryDb db, SamplingTimeline schedule, CancellationToken token, bool includeMarker = true)
    {
        using var c = db.Database.GetDbConnection().CreateCommand(); c.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        c.CommandText = "SELECT Identity FROM DiagnosticDataset WHERE Id=1";
        var dataset = (string?)await c.ExecuteScalarAsync(token) ?? throw new InvalidOperationException("Missing diagnostic dataset identity.");
        c.CommandText = "SELECT Token FROM DiagnosticRevisions WHERE Kind=3 AND Time=0";
        var global = (string?)await c.ExecuteScalarAsync(token);
        c.CommandText = "PRAGMA schema_version"; var schema = await c.ExecuteScalarAsync(token);
        var marker = !includeMarker ? null : await db.Samples.Where(s => s.Key == "alternativePowerEnabled" || s.Key == "alternativePowerGeneration"
            || s.Key == "alternativeHeatpumpPower" || s.Key == "alternativeHeaterPower").MinAsync(s => (long?)s.Time, token);
        var confirmedProfiles = await ConfirmedPowerProfiles.Load(db, token);
        return JsonSerializer.Serialize(new { dataset, global, schema, marker, schedule.Periods, confirmedProfiles, Method = DiagnosticCacheSchema.Version });
    }
    private static Task<long?> DiagnosticSuccessor(HistoryDb db, string[] keys, long horizon, CancellationToken token) =>
        db.Samples.Where(s => keys.Contains(s.Key) && s.Time > horizon).MinAsync(s => (long?)s.Time, token);

    private static async Task<string> DayStamp(HistoryDb db, CachePart part, string context, SamplingTimeline schedule, string kind, CancellationToken token)
    {
        var first = Math.Max(0, part.From - CompressorRunTracker.GapToleranceSeconds - schedule.MaximumSeconds);
        var end = part.To + CompressorRunTracker.GapToleranceSeconds + schedule.MaximumSeconds;
        var seed = await DiagnosticSeed(db, first, token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string s) => hash.AppendData(Encoding.UTF8.GetBytes(s + "\n"));
        var keys = kind == "period" ? CopKeys : [.. CopKeys, "dhwTemperature", "sterilizationState", "outsideTemperature"];
        Add((await DiagnosticSuccessor(db, keys, end, token))?.ToString(CultureInfo.InvariantCulture) ?? "no-successor");
        Add(context); Add(JsonSerializer.Serialize(seed)); Add(part.From.ToString(CultureInfo.InvariantCulture)); Add(part.To.ToString(CultureInfo.InvariantCulture));
        using var c = db.Database.GetDbConnection().CreateCommand(); c.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        c.CommandText = """
            SELECT Kind,Time,Token FROM DiagnosticRevisions
            WHERE (Kind=1 AND Time >= $from AND Time <= $to) OR (Kind=2 AND Time >= $rawFrom AND Time < $rawTo)
            ORDER BY Kind,Time
            """;
        void Parameter(string name, long value) { var p = c.CreateParameter(); p.ParameterName = name; p.Value = value; c.Parameters.Add(p); }
        Parameter("$from", first); Parameter("$to", end); Parameter("$rawFrom", first / 30 * 30); Parameter("$rawTo", (end / 30 + 1) * 30);
        await using var r = await c.ExecuteReaderAsync(token);
        while (await r.ReadAsync(token)) { token.ThrowIfCancellationRequested(); Add(r.GetInt64(0) + ":" + r.GetInt64(1) + ":" + r.GetString(2)); }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private async Task<DayPlan> DiagnosticDays(HistoryDb db, long from, long to, string kind, SamplingTimeline schedule, CancellationToken token, IProgress<DiagnosticProgress>? progress = null)
    {
        var parts = DiagnosticParts(from, to);
        progress?.Report(new(0, parts.Length, "checking"));
        var context = await CacheContext(db, schedule, token);
        var latest = await db.Samples.MaxAsync(s => (long?)s.Time, token) ?? 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string? retainFrom;
        using (var c = db.Database.GetDbConnection().CreateCommand()) {
            c.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            c.CommandText = "SELECT Token FROM DiagnosticRevisions WHERE Kind=4 AND Time=0";
            retainFrom = (string?)await c.ExecuteScalarAsync(token);
        }
        foreach (var part in parts) {
            var settled = part.To + CompressorRunTracker.GapToleranceSeconds + schedule.MaximumSeconds;
            if (!part.Whole || settled > now || settled > latest || retainFrom is not null && string.CompareOrdinal(part.Date, retainFrom) < 0) continue;
            part.Stamp = await DayStamp(db, part, context, schedule, kind, token);
            using var c = db.Database.GetDbConnection().CreateCommand(); c.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            c.CommandText = "SELECT Payload,Hash FROM DiagnosticDays WHERE Date=$date AND Kind=$kind AND Stamp=$stamp";
            foreach (var (name, value) in new[] { ("$date", part.Date), ("$kind", kind), ("$stamp", part.Stamp) }) {
                var p = c.CreateParameter(); p.ParameterName = name; p.Value = value; c.Parameters.Add(p);
            }
            await using var r = await c.ExecuteReaderAsync(token);
            if (!await r.ReadAsync(token)) continue;
            var payload = r.GetString(0);
            if (payload.Length > MaximumCachePayload || Digest(payload) != r.GetString(1)) continue;
            try {
                var state = JsonSerializer.Deserialize<DayPayload>(payload);
                var valid = kind == "period" ? state?.Period is { } p && p.From == part.From && p.To == part.To
                    : state?.Outdoor is { } o && o.Window.From == part.From && o.Window.To == part.To && o.Window.Date == part.Date;
                if (valid) { part.State = state; part.Hit = true; }
            }
            catch (JsonException) { /* Disposable or obsolete cache: rebuild from original measurements. */ }
        }
        var completed = parts.Count(p => p.Hit);
        progress?.Report(new(completed, parts.Length, "processing"));
        var pending = new List<CacheWrite>();
        for (var i = 0; i < parts.Length;) {
            if (parts[i].State is not null) { i++; continue; }
            var start = i++;
            // Bounded cold chunks, with original context and neighbours on both
            // sides. Each kind retains its own original timestamp union.
            while (i < parts.Length && parts[i].State is null && i - start < 5) i++;
            var chunk = parts[start..i];
            if (kind == "period") {
                var analyses = chunk.Select(p => new PeriodEfficiencyAnalysis(p.From, p.To)).ToArray();
                await foreach (var row in DiagnosticFrames(chunk[0].From, chunk[^1].To, false, token, shared: db, resolveSources: true, recordedSchedule: schedule))
                    foreach (var analysis in analyses) analysis.Observe(row.Energy);
                for (var n = 0; n < chunk.Length; n++) chunk[n].State = new(analyses[n].ExportState(), null);
            }
            else {
                var flow = await OutdoorContext(db, chunk[0].From, chunk[^1].To, token, schedule);
                var analyses = chunk.Select(p => new OutdoorEfficiencyAnalysis([new(p.Date, p.From, p.To)], flow)).ToArray();
                await foreach (var row in DiagnosticFrames(chunk[0].From, chunk[^1].To, true, token, true, db, true, schedule))
                    foreach (var analysis in analyses) analysis.Observe(row);
                for (var n = 0; n < chunk.Length; n++) chunk[n].State = new(null, analyses[n].ExportDay());
            }
            token.ThrowIfCancellationRequested();
            completed += chunk.Length;
            progress?.Report(new(completed, parts.Length, "processing"));
            token.ThrowIfCancellationRequested();
            foreach (var part in chunk) {
                if (part.Stamp is null) continue;
                var payload = JsonSerializer.Serialize(part.State);
                if (payload.Length <= MaximumCachePayload) pending.Add(new(part.Date, kind, part.Stamp, payload, Digest(payload)));
            }
        }
        return new(parts, new(parts.Count(p => p.Hit), parts.Count(p => !p.Hit && p.Stamp is not null), parts.Count(p => p.Stamp is null)), pending);
    }
    private async Task SaveDiagnosticDays(IReadOnlyList<CacheWrite> pending, CancellationToken token)
    {
        // Never upgrade the long read transaction to a writer. Entries retain
        // the stamp of that immutable read snapshot; later changes simply miss.
        if (pending.Count == 0 || !await writer.WaitAsync(0, token)) return;
        try {
            await using var db = new HistoryDb(options);
            await db.Database.OpenConnectionAsync(token);
            await using var tx = await db.Database.BeginTransactionAsync(token);
            foreach (var row in pending) {
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO DiagnosticDays(Date,Kind,Stamp,Payload,Hash) SELECT {row.Date},{row.Kind},{row.Stamp},{row.Payload},{row.Hash} WHERE {row.Date} >= COALESCE((SELECT Token FROM DiagnosticRevisions WHERE Kind=4 AND Time=0),'0000-00-00') ON CONFLICT(Date,Kind) DO UPDATE SET Stamp=excluded.Stamp,Payload=excluded.Payload,Hash=excluded.Hash", token);
            }
            await tx.CommitAsync(token);
        }
        catch (SqliteException e) when (e.SqliteErrorCode is 5 or 6) { /* A busy cache must not hold up recording or invalidate a completed read. */ }
        finally { writer.Release(); }
    }
    public async Task ClearDiagnosticCacheAsync(CancellationToken token)
    {
        await writer.WaitAsync(token);
        try {
            await using var db = new HistoryDb(options);
            if (await DiagnosticCacheSchema.Valid(db, token)) await db.Database.ExecuteSqlRawAsync("DELETE FROM DiagnosticDays", token);
        }
        finally { writer.Release(); }
    }
}
