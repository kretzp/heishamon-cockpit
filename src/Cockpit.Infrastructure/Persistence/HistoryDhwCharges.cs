using Cockpit.Application;
using Cockpit.Domain;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    public async Task<DhwDiaryResult> DhwChargesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken token)
    {
        if (from < DateTimeOffset.UnixEpoch || to <= from || to - from > TimeSpan.FromDays(31)
            || from.Ticks % TimeSpan.TicksPerSecond != 0 || to.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new HistoryRequestException("invalid_dhw_range", "Warmwasser: maximal 31 Tage mit sekundengenauen Grenzen.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var first = from.ToUnixTimeSeconds(); var end = to.ToUnixTimeSeconds();
        var analysis = new DhwChargeAnalysis(first, end);
        await readers.WaitAsync(deadline.Token);
        try
        {
            await foreach (var row in DiagnosticFrames(first, end, true, deadline.Token)) analysis.Observe(row);
            return analysis.Finish();
        }
        finally { readers.Release(); }
    }
}
