using System.Globalization;
using Cockpit.Application;
using Cockpit.Domain;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    public async Task<OutdoorEfficiencyResult> OutdoorEfficiencyAsync(DateOnly from, DateOnly to, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, EnergyCalendar.Berlin).DateTime);
        if (from < new DateOnly(1970, 1, 1) || to <= from || to.DayNumber - from.DayNumber > 30 || to > today)
            throw new HistoryRequestException("invalid_outdoor_range", "Temperaturprofil: 1 bis 30 abgeschlossene Kalendertage in Europe/Berlin erforderlich; Bis ist ausschließlich.");
        var windows = Enumerable.Range(0, to.DayNumber - from.DayNumber).Select(offset => {
            var day = from.AddDays(offset);
            return new OutdoorDayWindow(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                EnergyCalendar.Midnight(day).ToUnixTimeSeconds(), EnergyCalendar.Midnight(day.AddDays(1)).ToUnixTimeSeconds());
        }).ToArray();
        var analysis = new OutdoorEfficiencyAnalysis(windows);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        await readers.WaitAsync(deadline.Token);
        try
        {
            await foreach (var row in DiagnosticFrames(windows[0].From, windows[^1].To, true, deadline.Token, true)) analysis.Observe(row);
            return analysis.Finish();
        }
        finally { readers.Release(); }
    }
}
