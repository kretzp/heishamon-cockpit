using System.Globalization;
using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    public async Task<OutdoorEfficiencyResult> OutdoorEfficiencyAsync(DateOnly from, DateOnly to, CancellationToken token)
    {
        var windows = OutdoorWindows(from, to);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        token = deadline.Token;
        await readers.WaitAsync(token);
        try {
            var pending = new List<CacheWrite>();
            OutdoorEfficiencyResult result;
            await using (var db = new HistoryDb(options)) {
                await db.Database.OpenConnectionAsync(token);
                await using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
                await db.Database.UseTransactionAsync(transaction, token);
                var schedule = await DiagnosticSchedule(db, token);
                result = await DiagnosticOutdoorProfile(db, windows, false, schedule, pending, token);
            }
            await SaveDiagnosticDays(pending, token);
            return result;
        }
        finally { readers.Release(); }
    }
    private static OutdoorDayWindow[] OutdoorWindows(DateOnly from, DateOnly to)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, EnergyCalendar.Berlin).DateTime);
        if (from < new DateOnly(1970, 1, 1) || to <= from || to.DayNumber - from.DayNumber > 30 || to > today)
            throw new HistoryRequestException("invalid_outdoor_range", "Temperaturprofil: 1 bis 30 abgeschlossene Kalendertage in Europe/Berlin erforderlich; Bis ist ausschließlich.");
        return Enumerable.Range(0, to.DayNumber - from.DayNumber).Select(offset => {
            var day = from.AddDays(offset);
            return new OutdoorDayWindow(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                EnergyCalendar.Midnight(day).ToUnixTimeSeconds(), EnergyCalendar.Midnight(day.AddDays(1)).ToUnixTimeSeconds());
        }).ToArray();
    }

    public async Task<OutdoorComparisonResult> OutdoorComparisonAsync(DateOnly fromA, DateOnly toA, DateOnly fromB, DateOnly toB, CancellationToken token)
    {
        var windowsA = OutdoorWindows(fromA, toA); var windowsB = OutdoorWindows(fromB, toB);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        token = deadline.Token;
        await readers.WaitAsync(token);
        try {
            var pending = new List<CacheWrite>();
            OutdoorComparisonResult result;
            await using (var db = new HistoryDb(options)) {
                await db.Database.OpenConnectionAsync(token);
                await using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
                await db.Database.UseTransactionAsync(transaction, token);
                var schedule = await DiagnosticSchedule(db, token);
                var a = await DiagnosticOutdoorProfile(db, windowsA, true, schedule, pending, token);
                var b = fromA == fromB && toA == toB ? a : await DiagnosticOutdoorProfile(db, windowsB, true, schedule, pending, token);
                token.ThrowIfCancellationRequested();
                result = OutdoorComparisonResult.Create(a, b);
            }
            await SaveDiagnosticDays(pending, token);
            return result;
        }
        finally { readers.Release(); }
    }

    private async Task<OutdoorEfficiencyResult> DiagnosticOutdoorProfile(HistoryDb db, OutdoorDayWindow[] windows,
        bool includeFlow, SamplingTimeline schedule, List<CacheWrite> pending, CancellationToken token)
    {
        if (diagnosticCacheEnabled && await DiagnosticCacheSchema.Valid(db, token)) {
            var plan = await DiagnosticDays(db, windows[0].From, windows[^1].To, "outdoor", schedule, token);
            var analysis = new OutdoorEfficiencyAnalysis(windows, includeFlow ? [] : null);
            foreach (var part in plan.Parts) analysis.MergeDay(part.State!.Outdoor!);
            pending.AddRange(plan.Pending);
            return analysis.Finish() with { Cache = plan.Usage };
        }
        else {
            var context = includeFlow ? await OutdoorContext(db, windows[0].From, windows[^1].To, token, schedule) : null;
            var analysis = new OutdoorEfficiencyAnalysis(windows, context);
            await foreach (var row in DiagnosticFrames(windows[0].From, windows[^1].To, true, token, true, db, true, schedule)) analysis.Observe(row);
            return analysis.Finish();
        }
    }

    private async Task<IReadOnlyList<FlowContextSegment>> OutdoorContext(HistoryDb db, long from, long to, CancellationToken token, SamplingTimeline? recordedSchedule = null)
    {
        var schedule = recordedSchedule ?? Volatile.Read(ref timeline); var first = Math.Max(0, from - schedule.MaximumSeconds);
        var rows = await db.Samples.AsNoTracking().Where(s => (s.Key == "flowTemperature" || s.Key == "mainTargetTemperature")
            && s.Time >= first && s.Time < to).OrderBy(s => s.Time).Take(1_100_001).ToArrayAsync(token);
        if (rows.Length > 1_100_000)
            throw new HistoryRequestException("too_many_context_samples", "Zu viele Vorlaufmessungen. Bitte Zeiträume verkürzen.");
        // Independent channel intervals; an off-grid context record must never
        // create a timestamp in PowerFrames or interrupt an original energy pair.
        (long From, long To, double? Value)[] Channel(string key)
        {
            var samples = rows.Where(r => r.Key == key).ToArray();
            return samples.Select((s, i) => (s.Time, Math.Min(schedule.End(s.Time), i + 1 < samples.Length ? samples[i + 1].Time : to),
                s.Quality == 1 && !s.Retained && s.Value is >= 0 and <= 80 ? s.Value : null)).ToArray();
        }
        var actual = Channel("flowTemperature"); var target = Channel("mainTargetTemperature");
        var boundaries = actual.Concat(target).SelectMany(s => new[] { s.From, s.To }).Where(t => t >= from && t <= to)
            .Append(from).Append(to).Distinct().Order().ToArray();
        var segments = new List<FlowContextSegment>(); var a = 0; var b = 0;
        for (var i = 0; i + 1 < boundaries.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var start = boundaries[i]; var end = boundaries[i + 1];
            while (a < actual.Length && actual[a].To <= start) a++;
            while (b < target.Length && target[b].To <= start) b++;
            var av = a < actual.Length && actual[a].From <= start ? actual[a].Value : null;
            var bv = b < target.Length && target[b].From <= start ? target[b].Value : null;
            if (av is null && bv is null) continue;
            if (segments.LastOrDefault() is { } last && last.To == start && last.ActualC == av && last.TargetC == bv)
                segments[^1] = last with { To = end };
            else segments.Add(new(start, end, av, bv));
        }
        return segments;
    }
}
