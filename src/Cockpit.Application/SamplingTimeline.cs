namespace Cockpit.Application;

public sealed record SamplingPeriod(long From, int SampleSeconds);

// Periods and samples use UTC seconds and half-open ranges. A period starts on
// its own UTC grid; the initial period also describes legacy databases.
public sealed class SamplingTimeline(IReadOnlyList<SamplingPeriod> periods)
{
    public IReadOnlyList<SamplingPeriod> Periods { get; } = periods;
    public int MaximumSeconds => Periods.Max(p => p.SampleSeconds);
    public SamplingPeriod At(long time) => Periods.LastOrDefault(p => p.From <= time) ?? Periods[0];
    public long End(long time) => Math.Min(time + At(time).SampleSeconds,
        Periods.FirstOrDefault(p => p.From > time)?.From ?? long.MaxValue);
    public bool Consecutive(long from, long to) => to > from && End(from) == to;
    public long Expected(long from, long to)
    {
        long count = 0;
        for (var i = 0; i < Periods.Count; i++)
        {
            var period = Periods[i];
            var start = Math.Max(from, period.From);
            var end = Math.Min(to, i + 1 < Periods.Count ? Periods[i + 1].From : long.MaxValue);
            if (end > start) count += (end + period.SampleSeconds - 1) / period.SampleSeconds
                - (start + period.SampleSeconds - 1) / period.SampleSeconds;
        }
        return count;
    }
    public int GridSeconds(long from, long to)
    {
        static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
        // Every bucket boundary must also be a boundary of every contributing
        // sampling grid. Otherwise a coarse sample would straddle two buckets.
        var grid = 0;
        for (var i = 0; i < Periods.Count; i++)
            if (Periods[i].From < to && (i + 1 == Periods.Count || Periods[i + 1].From > from))
                grid = grid == 0 ? Periods[i].SampleSeconds : grid / Gcd(grid, Periods[i].SampleSeconds) * Periods[i].SampleSeconds;
        return grid == 0 ? Periods[0].SampleSeconds : grid;
    }
    public int GridSeconds(DateTimeOffset from, DateTimeOffset to) => GridSeconds(from.ToUnixTimeSeconds(),
        to.ToUnixTimeSeconds() + (to.Ticks % TimeSpan.TicksPerSecond == 0 ? 0 : 1));
}
