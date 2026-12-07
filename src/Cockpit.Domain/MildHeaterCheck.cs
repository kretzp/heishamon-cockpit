namespace Cockpit.Domain;

public sealed record HeaterDayWindow(string Date, long From, long To);
public sealed record MildHeaterDay(string Date, long From, long To, long TemperatureSeconds, double? MeanTemperatureC,
    bool Mild, bool AssessedHeatingDay, long UnknownSeconds, HeaterEnergyEvidence Energy);
public sealed record MildHeaterCheck(long From, long To, string Status, string ReasonCode, int MildDays,
    int AssessedHeatingDays, int ExcludedDays, double ProvenKwh, double DefrostKwh, double OffSignalKwh,
    long UnknownSeconds, IReadOnlyList<MildHeaterDay> Days, IReadOnlyList<string> Sources)
{
    public HeaterSignalEvidence? Signal { get; init; }
    public string MethodVersion => "heater-mild-weather-v1";
    public double MildFromC => 5;
    public double ThresholdKwh => 2;
    public int MinimumHeatingDays => 3;
}

public sealed class MildHeaterAnalysis(IReadOnlyList<HeaterDayWindow> windows)
{
    private sealed class Day(HeaterDayWindow window)
    {
        public readonly HeaterDayWindow Window = window;
        public readonly Dictionary<long, (double Sum, long Seconds)> Hours = [];
        public readonly HeaterEnergyTotals Totals = new(true);
    }
    private readonly Day[] days = windows.Select(w => new Day(w)).ToArray();
    private DiagnosticFrame? previous;
    private MildHeaterCheck? result;

    public void Observe(DiagnosticFrame row)
    {
        if (result is not null) return;
        if (previous is { } before && before.OutsideTemperatureC is >= -35 and <= 45)
        {
            var until = Math.Min(row.Energy.Time, before.Energy.ExpectedNext);
            var slice = HeaterInterval.Create(before, row);
            foreach (var day in days)
            {
                var start = Math.Max(before.Energy.Time, day.Window.From);
                var end = Math.Min(until, day.Window.To);
                while (start < end)
                {
                    var hour = start / 3600;
                    var next = Math.Min(end, (hour + 1) * 3600);
                    var seconds = next - start;
                    var old = day.Hours.GetValueOrDefault(hour);
                    day.Hours[hour] = (old.Sum + before.OutsideTemperatureC.Value * seconds, old.Seconds + seconds);
                    if (slice is not null) day.Totals.Add(slice, seconds);
                    start = next;
                }
            }
        }
        previous = row;
    }

    public MildHeaterCheck Finish()
    {
        if (result is not null) return result;
        var rows = days.Select(day => {
            var temperatureSeconds = day.Hours.Values.Sum(h => h.Seconds);
            var mean = day.Hours.Count > 0 ? day.Hours.Values.Average(h => h.Sum / h.Seconds) : (double?)null;
            var mild = temperatureSeconds >= 20 * 3600 && mean >= 5;
            var energy = day.Totals.Result();
            var assessed = mild && energy.HeatingHeatKwh > 0 && energy.KnownSeconds == temperatureSeconds && energy.Sources.Count == 1;
            return new MildHeaterDay(day.Window.Date, day.Window.From, day.Window.To, temperatureSeconds, mean, mild,
                assessed, day.Window.To - day.Window.From - energy.KnownSeconds, energy);
        }).ToArray();
        var mildRows = rows.Where(d => d.Mild).ToArray();
        var sources = mildRows.SelectMany(d => d.Energy.Sources).Distinct().Take(65).ToArray();
        // Only heating-mode heater energy belongs in the weather check. The
        // caller filters the frame's meter contributions below, not its weather.
        var proven = mildRows.Sum(d => d.Energy.ProvenKwh);
        var assessedCount = rows.Count(d => d.AssessedHeatingDay);
        var status = sources.Length > 1 ? "notAssessable" : proven + 1e-9 >= 2 ? "attention" : assessedCount >= 3 ? "normal" : "notAssessable";
        var reason = sources.Length > 1 ? "sourceChanges" : status == "attention" ? "thresholdReached" : status == "normal" ? "belowThreshold"
            : mildRows.Length == 0 ? "insufficientWeather" : sources.Length == 0 ? "missingMeter"
            : mildRows.Any(d => d.Energy.KnownSeconds < d.TemperatureSeconds) ? "incompleteEvidence" : "insufficientMildDays";
        return result = new(windows[0].From, windows[^1].To, status, reason, mildRows.Length, assessedCount,
            rows.Count(d => d.TemperatureSeconds < 20 * 3600 || d.Mild && (d.Energy.KnownSeconds < d.TemperatureSeconds || d.Energy.Sources.Count != 1)), proven,
            mildRows.Sum(d => d.Energy.DefrostKwh), mildRows.Sum(d => d.Energy.OffSignalKwh),
            mildRows.Sum(d => d.UnknownSeconds), rows, sources);
    }
}
