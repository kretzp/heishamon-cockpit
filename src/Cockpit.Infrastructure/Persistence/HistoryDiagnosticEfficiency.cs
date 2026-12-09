using System.Globalization;
using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    public async Task<PeriodEfficiencyResult> DiagnosticEfficiencyAsync(DateTimeOffset from, DateTimeOffset to,
        PeriodEfficiencyPolicy policy, CancellationToken token)
    {
        if (from < DateTimeOffset.UnixEpoch || to <= from || to - from > TimeSpan.FromDays(31)
            || from.Ticks % TimeSpan.TicksPerSecond != 0 || to.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new HistoryRequestException("invalid_efficiency_range", "Effizienz: maximal 31 Tage mit sekundengenauen Grenzen.");
        policy.Validate();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30)); token = deadline.Token;
        var start = from.ToUnixTimeSeconds(); var end = to.ToUnixTimeSeconds();
        var analysis = new PeriodEfficiencyAnalysis(start, end, policy.MinimumElectricalKwh);
        await readers.WaitAsync(token);
        try
        {
            await using var db = new HistoryDb(options);
            await db.Database.OpenConnectionAsync(token);
            await using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
            await db.Database.UseTransactionAsync(transaction, token);
            await foreach (var row in DiagnosticFrames(start, end, false, token, shared: db, resolveSources: true)) analysis.Observe(row.Energy);
            return analysis.Finish();
        }
        finally { readers.Release(); }
    }

    private async IAsyncEnumerable<DiagnosticFrame> DiagnosticFrames(long start, long end, bool details,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token, bool heaterChecks = false, HistoryDb? shared = null, bool resolveSources = false)
    {
        var schedule = Volatile.Read(ref timeline);
        var first = Math.Max(0, start - CompressorRunTracker.GapToleranceSeconds - schedule.MaximumSeconds);
        await using var owned = shared is null ? new HistoryDb(options) : null;
        var db = shared ?? owned!;
        var provenance = resolveSources ? await LegacyEfficiencySources.Load(db, first, end + CompressorRunTracker.GapToleranceSeconds + schedule.MaximumSeconds, token) : null;
        // Unfiltered source metadata also detects missing leading markers
        // when external powers or a configuration generation were recorded.
        var firstMarker = await db.Samples.Where(s => s.Key == "alternativePowerEnabled"
            || s.Key == "alternativePowerGeneration" || s.Key == "alternativeHeatpumpPower" || s.Key == "alternativeHeaterPower")
            .Select(s => (long?)s.Time).MinAsync(token);
        // Seed persisted historical context so selecting a window inside a
        // DHW-origin defrost cannot silently relabel that defrost as heat.
        var prior = await (from valve in db.Samples
            join thaw in db.Samples on valve.Time equals thaw.Time
            where valve.Key == "threeWayValveState" && thaw.Key == "defrostState"
                && valve.Time < first && valve.Quality == 1 && !valve.Retained && (valve.Value == 0 || valve.Value == 1)
                && thaw.Quality == 1 && !thaw.Retained && thaw.Value == 0
            orderby valve.Time descending
            select new { Valve = valve.Value, Mode = db.Samples
                .Where(mode => mode.Time == valve.Time && mode.Key == "operatingMode"
                    && mode.Quality == 1 && !mode.Retained && mode.Value >= 0 && mode.Value <= 8)
                .Select(mode => mode.Value).FirstOrDefault() }).FirstOrDefaultAsync(token);
        string? lastMode = prior is null ? null : prior.Valve == 1 ? "dhw" : prior.Mode is 1 or 5 or 7 ? "cooling" : "heat";
        // Keep at most a short unresolved block, rather than a month of power frames.
        var frames = new List<PowerFrame>();
        var phases = new List<CyclePhase>();
        PowerFrame? previousFrame = null;
        IEnumerable<DiagnosticFrame> Flush()
        {
            var assigned = CyclePhaseAssignment.Assign(phases).ToDictionary(p => p.From);
            foreach (var frame in frames)
            {
                var phase = assigned[frame.Time];
                var energyMode = phase.Phase switch {
                    "heating" => "heat", "hotWater" => "dhw", "cooling" => "cooling",
                    "defrost" => lastMode ?? "heat", _ => lastMode ?? "heat"
                };
                var observation = DiagnosticObservation(frame, firstMarker, energyMode, phase.Phase == "defrost", phase.Phase is "unknown" or "gap" or "outage") with { DerivedMode = phase.Derived };
                if (provenance is not null) observation = provenance.Resolve(observation, frame);
                if (phase.Phase is "heating" or "hotWater" or "cooling") lastMode = energyMode;
                bool? Flag(int index) => frame.Values[index] is 0 or 1 ? frame.Values[index] == 1 : null;
                var temperature = details && frame.Values[15] is { } temp && double.IsFinite(temp) ? temp : (double?)null;
                yield return new(observation, phase.Phase, temperature, details ? Flag(16) : null,
                    Flag(8), frame.Values[6] is { } frequency ? frequency > 0 : null) {
                        ReportedDefrost = Flag(7), AuxiliaryMeasured = observation.ElectricalSource == "alternative-mqtt",
                        OutsideTemperatureC = heaterChecks ? frame.Values[17] : null
                    };
            }
            frames.Clear();
            var last = phases.LastOrDefault();
            phases.Clear();
            if (last is not null) phases.Add(last);
        }
        var keys = heaterChecks ? [.. CopKeys, "dhwTemperature", "sterilizationState", "outsideTemperature"]
            : details ? [.. CopKeys, "dhwTemperature", "sterilizationState"] : CopKeys;
        await foreach (var frame in PowerFrames(keys, first, end + CompressorRunTracker.GapToleranceSeconds + schedule.MaximumSeconds, token, db))
        {
            if (previousFrame is { } previous && previous.End < frame.Time)
                phases.Add(new(previous.End, frame.Time, "gap"));
            // Standby still has an energy mode; missing compressor data is a gap.
            var phase = frame.Values[6] is null ? "gap" : frame.Values[7] == 1 ? "defrost"
                : frame.Values[10] == 1 ? "hotWater"
                : frame.Values[10] == 0 ? frame.Values[9] is 1 or 5 or 7 ? "cooling" : "heating" : "unknown";
            phases.Add(new(frame.Time, frame.End, phase, frame.Values[3], frame.Values[4], frame.Values[7] == 1));
            frames.Add(frame);
            previousFrame = frame;
            if (phase is not ("gap" or "unknown") || frame.End - frames[0].Time > CompressorRunTracker.GapToleranceSeconds)
                foreach (var row in Flush()) yield return row;
        }
        foreach (var row in Flush()) yield return row;
    }

    private static EfficiencyObservation DiagnosticObservation(PowerFrame frame, long? firstMarker, string phase, bool defrost, bool unknown)
    {
        // Quality was assigned by the recorder. Historical energy does not
        // reapply today's COP freshness, pair-skew or minimum-watt policy.
        double? Recorded(int i) => frame.Values[i] is { } value && double.IsFinite(value) && value >= 0 ? value : null;
        var state = Recorded(9); var valve = Recorded(10);
        var markerEra = firstMarker.HasValue && frame.Time >= firstMarker.Value;
        var marker = Recorded(13); var generation = Recorded(14);
        var sourceValid = !markerEra || marker is 0 or 1 && generation is >= 0 and <= 9007199254740991d
            && generation == Math.Truncate(generation.Value);
        var alternative = markerEra && marker == 1;
        var electricalSource = !sourceValid ? null : alternative ? "alternative-mqtt" : "heishamon-extra";
        var identity = sourceValid ? markerEra ? generation!.Value.ToString(CultureInfo.InvariantCulture) : "legacy" : null;
        var thermal = phase == "heat" ? Recorded(3) : phase == "dhw" ? Recorded(4) : 0d;
        var electric = alternative ? Recorded(11) : Recorded(phase == "heat" ? 0 : phase == "dhw" ? 2 : 1);
        var auxiliary = alternative ? Recorded(12) : Recorded(8) == 0 ? 0d : (double?)null;
        var reason = !sourceValid ? "invalidSource" : electric is null || thermal is null ? "invalidPower" : unknown ? "unknown" : null;
        return new(frame.Time, frame.End, unknown ? "unknown" : phase, state is >= 0 and <= 8 && state == Math.Truncate(state.Value) ? (int)state : null,
            electricalSource, identity, electric, thermal, frame.End, reason) {
                Running = Recorded(6) > 0 || thermal > 0, IsDefrost = defrost, AuxiliaryWatts = auxiliary
            };
    }
}
