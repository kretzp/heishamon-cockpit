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
        var analysis = new OutdoorEfficiencyAnalysis(windows);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        await readers.WaitAsync(deadline.Token);
        try
        {
            await using var db = new HistoryDb(options);
            await db.Database.OpenConnectionAsync(deadline.Token);
            await using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
            await db.Database.UseTransactionAsync(transaction, deadline.Token);
            await foreach (var row in DiagnosticFrames(windows[0].From, windows[^1].To, true, deadline.Token, true, db, true)) analysis.Observe(row);
            return analysis.Finish();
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
        await readers.WaitAsync(deadline.Token);
        try
        {
            await using var db = new HistoryDb(options);
            await db.Database.OpenConnectionAsync(deadline.Token);
            await using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
            await db.Database.UseTransactionAsync(transaction, deadline.Token);
            async Task<OutdoorEfficiencyResult> Profile(OutdoorDayWindow[] windows)
            {
                var context = await OutdoorContext(db, windows[0].From, windows[^1].To, deadline.Token);
                var analysis = new OutdoorEfficiencyAnalysis(windows, context);
                await foreach (var row in DiagnosticFrames(windows[0].From, windows[^1].To, true, deadline.Token, true, db, true)) analysis.Observe(row);
                return analysis.Finish();
            }
            var a = await Profile(windowsA);
            var b = fromA == fromB && toA == toB ? a : await Profile(windowsB);
            deadline.Token.ThrowIfCancellationRequested();
            return OutdoorComparisonResult.Create(a, b);
        }
        finally { readers.Release(); }
    }

    private async Task<IReadOnlyList<FlowContextSegment>> OutdoorContext(HistoryDb db, long from, long to, CancellationToken token)
    {
        var schedule = Volatile.Read(ref timeline); var first = Math.Max(0, from - schedule.MaximumSeconds);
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
