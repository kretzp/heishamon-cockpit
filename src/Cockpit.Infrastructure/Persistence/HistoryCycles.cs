using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.EntityFrameworkCore;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    private static readonly string[] CycleKeys = ["compressorFrequency", "defrostState", "operatingMode", "threeWayValveState"];

    public async Task<CycleResult> CyclesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken token)
    {
        if (from < DateTimeOffset.UnixEpoch || to <= from || to - from > TimeSpan.FromDays(7)
            || from.Ticks % TimeSpan.TicksPerSecond != 0 || to.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new HistoryRequestException("invalid_cycle_range", "Maximal 7 Tage mit sekundengenauen Grenzen.");

        var start = from.ToUnixTimeSeconds();
        var end = to.ToUnixTimeSeconds();
        var schedule = Volatile.Read(ref timeline);
        var step = schedule.MaximumSeconds;
        var first = Math.Max(0, start - step);
        var analysis = new CycleAnalysis(start, end);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        await readers.WaitAsync(deadline.Token);
        try
        {
            await using var db = new HistoryDb(options);
            var restartTimes = await db.Events.AsNoTracking()
                .Where(e => e.Time >= first && e.Time < end + 2 * step && e.Kind == "system" && e.Key == "recorder")
                .Select(e => e.Time).ToListAsync(deadline.Token);
            // A recorder restart may reuse a slot whose first sample belongs to an older instance.
            var restartSlots = restartTimes.Select(time => time - time % schedule.At(time).SampleSeconds).ToHashSet();
            await foreach (var frame in PowerFrames(CycleKeys, first, end + step, deadline.Token))
            {
                if (restartSlots.Contains(frame.Time))
                {
                    analysis.Observe(new(frame.Time, frame.End, null, null, null, null));
                    if (frame.Time >= end) break;
                    continue;
                }
                double? Fresh(int i) => frame.Values[i] is { } value && double.IsFinite(value) && value >= 0
                    && frame.Received[i] is { } received && received < frame.End * 1000
                    && frame.Time * 1000 - received <= CopPolicy.MaxAgeSeconds * 1000L ? value : null;
                int? Enum(int i, int max) => Fresh(i) is { } value && value <= max && value == Math.Truncate(value)
                    ? (int)value : null;
                analysis.Observe(new(frame.Time, frame.End, Fresh(0) is { } frequency ? frequency > 0 : null,
                    Enum(1, 1) is { } defrost ? defrost == 1 : null, Enum(2, 8), Enum(3, 1)));
                if (frame.Time >= end) break;
            }
            return analysis.Finish();
        }
        finally { readers.Release(); }
    }
}
