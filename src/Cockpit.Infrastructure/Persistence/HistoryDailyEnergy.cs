using System.Globalization;
using System.Text.Json;
using Cockpit.Application;
using Microsoft.EntityFrameworkCore;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    private readonly SemaphoreSlim dailyEnergy = new(1, 1);

    // A cached result depends on samples on both sides of Berlin midnight.
    // Reuse the recorder's persistent revision tokens, including late imports.
    private async Task<Dictionary<string, string>> EnergyStamps(HistoryDb db, EnergyDay[] days,
        int maxPairSeconds, DateTimeOffset settled, CancellationToken token)
    {
        if (!await DiagnosticCacheSchema.Valid(db, token)) return new();
        var schedule = Volatile.Read(ref timeline);
        var margin = Math.Max(20, Math.Max(maxPairSeconds, schedule.MaximumSeconds));
        var sources = await MeterSourcesAsync(days[0].From, days[^1].To, token);
        var context = Digest($"energy-v3/{maxPairSeconds}/{await CacheContext(db, schedule, token, includeMarker: false)}");
        using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT group_concat(Token, '' ORDER BY Kind, Time)
            FROM DiagnosticRevisions WHERE Kind=5 AND Time BETWEEN $start AND $end
            """;
        var start = command.CreateParameter(); start.ParameterName = "$start"; command.Parameters.Add(start);
        var end = command.CreateParameter(); end.ParameterName = "$end"; command.Parameters.Add(end);
        var stamps = new Dictionary<string, string>();
        foreach (var day in days.Where(d => d.To <= settled))
        {
            var from = day.From.ToUnixTimeSeconds() - margin;
            var to = day.To.ToUnixTimeSeconds() + margin;
            start.Value = from / 3600;
            end.Value = to / 3600;
            // A source boundary outside this window matters only by which side it falls on.
            long? raw = sources.LastRaw is { } time ? Math.Clamp(time, from * 1000 - 1, to * 1000 + 1) : null;
            var marker = Math.Clamp(sources.FirstMarker ?? long.MaxValue, from - 1, to + 1);
            stamps.Add(day.Date, Digest($"{context}/{raw}/{marker}/{await command.ExecuteScalarAsync(token)}"));
        }
        return stamps;
    }

    private static bool LosesCoverage(EnergyDay old, EnergyDay next) =>
        old.ValidSeconds > next.ValidSeconds || old.OutdoorTemperatureSamples > next.OutdoorTemperatureSamples
        || old.HeatpumpValidSeconds > next.HeatpumpValidSeconds || old.HeaterValidSeconds > next.HeaterValidSeconds;

    public async Task<EnergyResult> EnergyAsync(int year, int maxPairSeconds, DateTimeOffset now, CancellationToken token)
    {
        if (year < 1971 || year > TimeZoneInfo.ConvertTime(now, EnergyCalendar.Berlin).Year || maxPairSeconds is < 0 or > 3600)
            throw new HistoryRequestException("invalid_year", "Bitte ein Jahr ab 1971 bis zum aktuellen Jahr wählen.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30)); token = deadline.Token;
        await dailyEnergy.WaitAsync(token);
        try
        {
            var first = new DateOnly(year, 1, 1);
            var count = DateTime.IsLeapYear(year) ? 366 : 365;
            var days = Enumerable.Range(0, count).Select(i => {
                var date = first.AddDays(i);
                var from = EnergyCalendar.Midnight(date); var to = EnergyCalendar.Midnight(date.AddDays(1));
                return new EnergyDay(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), from, to, null,
                    0, (to - from).TotalSeconds, from > now ? "future" : to > now ? "current" : "missing");
            }).ToArray();
            await using var db = new HistoryDb(options);
            var prefix = year.ToString(CultureInfo.InvariantCulture) + "-";
            var saved = await db.DailyEnergy.Where(x => x.Date.StartsWith(prefix)).ToListAsync(token);
            var existing = saved.ToDictionary(x => x.Date);
            var sources = new HashSet<string>();
            int? maxGap = null;
            // A day may need the first sample after midnight to close its last interval.
            // Include the meter pairing window and allow the recorder time to commit.
            var settledBefore = now.AddSeconds(-Math.Max(20, Volatile.Read(ref timeline).MaximumSeconds) - 30);
            var stamps = await EnergyStamps(db, days, maxPairSeconds, settledBefore, token);
            using var fence = db.Database.GetDbConnection().CreateCommand();
            fence.CommandText = "SELECT Token FROM DiagnosticRevisions WHERE Kind=4 AND Time=0";
            var retained = stamps.Count > 0 ? (string?)await fence.ExecuteScalarAsync(token) : null;
            var cached = saved.Where(row => {
                if (retained is not null && string.CompareOrdinal(row.Date, retained) <= 0) return true;
                using var payload = JsonDocument.Parse(row.Payload);
                return stamps.TryGetValue(row.Date, out var stamp)
                    && payload.RootElement.TryGetProperty("Revision", out var revision) && revision.GetString() == stamp;
            }).ToDictionary(row => row.Date);
            for (var i = 0; i < count;)
            {
                if (cached.TryGetValue(days[i].Date, out var row) && days[i].To <= now)
                {
                    days[i] = JsonSerializer.Deserialize<EnergyDay>(row.Payload)!;
                    if (row.ElectricalSource != "none")
                    {
                        sources.Add(row.ElectricalSource);
                        maxGap = Math.Max(maxGap ?? 0, row.MaxGapSeconds ?? 0);
                    }
                    i++; continue;
                }
                if (days[i].From > now) { i++; continue; }
                var start = i++;
                while (i < count && days[i].From <= now && !cached.ContainsKey(days[i].Date)) i++;
                var result = await CalculateEnergyAsync(year, maxPairSeconds, now, days[start].From, days[i - 1].To, token);
                if (result.ElectricalSource != "none")
                {
                    sources.Add(result.ElectricalSource);
                    maxGap = Math.Max(maxGap ?? 0, result.MaxGapSeconds ?? 0);
                }
                for (var j = start; j < i; j++)
                {
                    days[j] = result.Days[j];
                    var preserve = false;
                    if (existing.TryGetValue(days[j].Date, out var previous))
                    {
                        var old = JsonSerializer.Deserialize<EnergyDay>(previous.Payload)!;
                        var from = old.From.ToUnixTimeSeconds();
                        var to = old.To.ToUnixTimeSeconds();
                        if (LosesCoverage(old, days[j])
                            && !await db.Samples.AnyAsync(s => s.Time >= from && s.Time < to, token))
                        {
                            preserve = true;
                            days[j] = old;
                            if (previous.ElectricalSource != "none") sources.Add(previous.ElectricalSource);
                            maxGap = Math.Max(maxGap ?? 0, previous.MaxGapSeconds ?? 0);
                        }
                    }
                    if (!stamps.TryGetValue(days[j].Date, out var revision)) continue;
                    var target = previous ?? new DailyEnergyRow { Date = days[j].Date };
                    var payload = JsonSerializer.SerializeToNode(days[j])!;
                    payload["Revision"] = revision;
                    target.Payload = payload.ToJsonString();
                    if (preserve) continue;
                    target.ElectricalSource = result.ElectricalSource;
                    target.MaxGapSeconds = result.MaxGapSeconds;
                    if (previous is null) db.DailyEnergy.Add(target);
                }
            }
            if (db.ChangeTracker.HasChanges())
            {
                await writer.WaitAsync(token);
                try { await db.SaveChangesAsync(token); }
                finally { writer.Release(); }
            }
            return new(year, source, "kWh", "Europe/Berlin", days) {
                ElectricalSource = sources.Count > 1 || sources.Contains("mixed") ? "mixed" : sources.SingleOrDefault() ?? "heishamon-extra",
                MaxGapSeconds = maxGap is > 0 ? maxGap : null };
        }
        finally { dailyEnergy.Release(); }
    }
}
