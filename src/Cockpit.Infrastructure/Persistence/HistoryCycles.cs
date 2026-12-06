using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.EntityFrameworkCore;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    private static readonly string[] CycleKeys = ["compressorFrequency", "defrostState", "operatingMode", "threeWayValveState", "heatPowerProduction", "dhwPowerProduction"];

    public async Task<CycleResult> CyclesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken token, int minimumRunMinutes = 10)
    {
        if (minimumRunMinutes is < 1 or > 60)
            throw new HistoryRequestException("invalid_minimum_run", "Die Mindestlaufzeit muss zwischen 1 und 60 Minuten liegen.");
        if (from < DateTimeOffset.UnixEpoch || to <= from || to - from > TimeSpan.FromDays(7)
            || from.Ticks % TimeSpan.TicksPerSecond != 0 || to.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new HistoryRequestException("invalid_cycle_range", "Maximal 7 Tage mit sekundengenauen Grenzen.");

        var start = from.ToUnixTimeSeconds();
        var end = to.ToUnixTimeSeconds();
        var schedule = Volatile.Read(ref timeline);
        var step = schedule.MaximumSeconds;
        var first = Math.Max(0, start - step);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var observedEnd = Math.Min(end, now);
        var analysis = new CycleAnalysis(start, end, minimumRunMinutes * 60, now);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        await readers.WaitAsync(deadline.Token);
        try
        {
            // Replay enough prior state for a run ending inside the window,
            // its preceding pause, and the independent rolling-24h warning.
            await using var db = new HistoryDb(options);
            var context = Math.Max(0, Math.Min(first, observedEnd - 86400));
            var off = await db.Samples.Where(s => s.Key == "compressorFrequency" && s.Time < context
                && s.Quality == 1 && !s.Retained && s.Value == 0).OrderByDescending(s => s.Time).Select(s => (long?)s.Time).FirstOrDefaultAsync(deadline.Token);
            var on = off.HasValue ? await db.Samples.Where(s => s.Key == "compressorFrequency" && s.Time < off.Value
                && s.Quality == 1 && !s.Retained && s.Value > 0).OrderByDescending(s => s.Time).Select(s => (long?)s.Time).FirstOrDefaultAsync(deadline.Token) : null;
            var prior = on.HasValue ? await db.Samples.Where(s => s.Key == "compressorFrequency" && s.Time < on.Value
                && s.Quality == 1 && !s.Retained && s.Value == 0).OrderByDescending(s => s.Time).Select(s => (long?)s.Time).FirstOrDefaultAsync(deadline.Token) : null;
            first = prior ?? off ?? 0;
            var contextEnd = Math.Min(now, end + CompressorRunTracker.GapToleranceSeconds + 1);
            await foreach (var frame in PowerFrames(CycleKeys, first, contextEnd + step, deadline.Token))
            {
                // PowerFrames already selects recorded valid, non-retained
                // measurements. No additional live receipt-age gate or
                // artificial blank slot merely because the recorder restarted.
                double? Recorded(int i) => frame.Values[i] is { } value && double.IsFinite(value) && value >= 0 ? value : null;
                int? Enum(int i, int max) => Recorded(i) is { } value && value <= max && value == Math.Truncate(value)
                    ? (int)value : null;
                analysis.Observe(new(frame.Time, frame.End, Recorded(0) is { } frequency ? frequency > 0 : null,
                    Enum(1, 1) is { } defrost ? defrost == 1 : null, Enum(2, 8), Enum(3, 1)) { HeatingWatts = Recorded(4), HotWaterWatts = Recorded(5) });
                if (frame.Time >= contextEnd) break;
            }
            return analysis.Finish(contextEnd);
        }
        finally { readers.Release(); }
    }
}
