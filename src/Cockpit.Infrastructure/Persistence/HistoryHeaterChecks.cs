using Cockpit.Application;
using Cockpit.Domain;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    public async Task<HeaterChecksResult> HeaterChecksAsync(DateTimeOffset to, CancellationToken token)
    {
        if (to < DateTimeOffset.UnixEpoch.AddDays(31) || to.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new HistoryRequestException("invalid_heater_check_range", "Heizstabprüfung: sekundengenauer Bezugszeitpunkt erforderlich.");
        var end = Math.Min(to.ToUnixTimeSeconds(), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var until = DateTimeOffset.FromUnixTimeSeconds(end);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(until, EnergyCalendar.Berlin).DateTime);
        var windows = Enumerable.Range(1, 7).Reverse().Select(offset => {
            var date = today.AddDays(-offset);
            return new HeaterDayWindow(date.ToString("yyyy-MM-dd"), EnergyCalendar.Midnight(date).ToUnixTimeSeconds(), EnergyCalendar.Midnight(date.AddDays(1)).ToUnixTimeSeconds());
        }).ToArray();
        var mild = new MildHeaterAnalysis(windows);
        var weatherSignal = new HeaterSignalAnalysis(windows[0].From, windows[^1].To);
        var dhwSignal = new HeaterSignalAnalysis(end - 30 * 86400L, end);
        var charges = new DhwHeaterAnalysis(end - 30 * 86400L, end);
        var diary = new DhwChargeAnalysis(Math.Max(0, end - 31 * 86400L), end, charges.Add);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        await readers.WaitAsync(deadline.Token);
        try
        {
            await foreach (var row in DiagnosticFrames(Math.Max(0, end - 31 * 86400L), end, true, deadline.Token, true))
            { mild.Observe(row); diary.Observe(row); weatherSignal.Observe(row); dhwSignal.Observe(row); }
            diary.Finish();
            return new(mild.Finish() with { Signal = weatherSignal.Finish() },
                charges.Finish() with { Signal = dhwSignal.Finish() });
        }
        finally { readers.Release(); }
    }
}
