using Cockpit.Application;
using Cockpit.Domain;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    public async Task<PlantCheckResult> PlantCheckAsync(DateTimeOffset from, DateTimeOffset to,
        PeriodEfficiencyPolicy policy, CancellationToken token)
    {
        if (from < DateTimeOffset.UnixEpoch || to <= from || to - from > TimeSpan.FromDays(7)
            || from.Ticks % TimeSpan.TicksPerSecond != 0 || to.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new HistoryRequestException("invalid_plant_check_range", "Anlagencheck: maximal 7 Tage mit sekundengenauen Grenzen.");
        policy.Validate();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var cycles = await CyclesAsync(from, to, deadline.Token);
        var first = from.ToUnixTimeSeconds(); var end = to.ToUnixTimeSeconds();
        var energy = new PeriodEfficiencyAnalysis(first, end, policy.MinimumElectricalKwh);
        var heater = new HeaterSignalAnalysis(first, end);
        var observedEnd = Math.Max(first, Math.Min(end, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        var operation = new ObservedOperationAnalysis(first, observedEnd, cycles.ShortCycling.MinimumRunSeconds);
        await readers.WaitAsync(deadline.Token);
        try
        {
            await foreach (var row in DiagnosticFrames(first, end, false, deadline.Token))
            {
                energy.Observe(row.Energy);
                heater.Observe(row);
                operation.Observe(row);
            }
            return PlantCheckAnalysis.Evaluate(first, end, cycles, energy.Finish(), heater.Finish(), operation.Finish());
        }
        finally { readers.Release(); }
    }
}
