using System.Globalization;
using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    public async Task<PeriodEfficiencyResult> DiagnosticEfficiencyAsync(DateTimeOffset from, DateTimeOffset to,
        PeriodEfficiencyPolicy policy, CancellationToken token, IProgress<DiagnosticProgress>? progress = null)
    {
        if (from < DateTimeOffset.UnixEpoch || to <= from || to - from > TimeSpan.FromDays(90) + TimeSpan.FromHours(1)
            || from.Ticks % TimeSpan.TicksPerSecond != 0 || to.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new HistoryRequestException("invalid_efficiency_range", "Effizienz: maximal 90 Tage (mit Zeitumstellungstoleranz) mit sekundengenauen Grenzen.");
        policy.Validate();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(120)); token = deadline.Token;
        var start = from.ToUnixTimeSeconds(); var end = to.ToUnixTimeSeconds();
        progress?.Report(new(0, DiagnosticParts(start, end).Length, "waiting"));
        await readers.WaitAsync(token);
        try
        {
            var pending = new List<CacheWrite>();
            PeriodEfficiencyResult result;
            await using (var db = new HistoryDb(options)) {
                await db.Database.OpenConnectionAsync(token);
                await using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
                await db.Database.UseTransactionAsync(transaction, token);
                var schedule = await DiagnosticSchedule(db, token);
                var analysis = new PeriodEfficiencyAnalysis(start, end, policy.MinimumElectricalKwh);
                if (diagnosticCacheEnabled && await DiagnosticCacheSchema.Valid(db, token)) {
                    var plan = await DiagnosticDays(db, start, end, "period", schedule, token, progress);
                    foreach (var part in plan.Parts) analysis.MergeState(part.State!.Period!);
                    result = analysis.Finish() with { Cache = plan.Usage };
                    pending.AddRange(plan.Pending);
                }
                else {
                    progress?.Report(new(0, DiagnosticParts(start, end).Length, "processing"));
                    var rawProgress = new RawDiagnosticProgress(start, end, progress);
                    await foreach (var row in DiagnosticFrames(start, end, false, token, shared: db, resolveSources: true, recordedSchedule: schedule)) {
                        analysis.Observe(row.Energy); rawProgress.Observe(row.Energy.Time);
                    }
                    result = analysis.Finish();
                }
                token.ThrowIfCancellationRequested();
            }
            progress?.Report(new(DiagnosticParts(start, end).Length, DiagnosticParts(start, end).Length, "finalizing"));
            await SaveDiagnosticDays(pending, token);
            return result;
        }
        finally { readers.Release(); }
    }

    private async IAsyncEnumerable<DiagnosticFrame> DiagnosticFrames(long start, long end, bool details,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token, bool heaterChecks = false, HistoryDb? shared = null, bool resolveSources = false, SamplingTimeline? recordedSchedule = null)
    {
        var schedule = recordedSchedule ?? Volatile.Read(ref timeline);
        var first = Math.Max(0, start - CompressorRunTracker.GapToleranceSeconds - schedule.MaximumSeconds);
        await using var owned = shared is null ? new HistoryDb(options) : null;
        var db = shared ?? owned!;
        var confirmedProfiles = resolveSources ? await ConfirmedPowerProfiles.Load(db, token) : [];
        var keys = heaterChecks ? [.. CopKeys, "dhwTemperature", "sterilizationState", "outsideTemperature"]
            : details ? [.. CopKeys, "dhwTemperature", "sterilizationState"] : CopKeys;
        var horizon = end + CompressorRunTracker.GapToleranceSeconds + schedule.MaximumSeconds;
        // One original successor distinguishes an interrupted pair from the
        // dataset's final unpaired sample, even across a multi-day outage.
        var successor = await DiagnosticSuccessor(db, keys, horizon, token);
        var provenanceFrom = first;
        LegacyEfficiencySources? previousProvenance = null;
        var provenanceUntil = first + 5 * 86400;
        var provenance = resolveSources ? await LegacyEfficiencySources.Load(db, first, provenanceUntil, token) : null;
        // Unfiltered source metadata also detects missing leading markers
        // when external powers or a configuration generation were recorded.
        var firstMarker = await db.Samples.Where(s => s.Key == "alternativePowerEnabled"
            || s.Key == "alternativePowerGeneration" || s.Key == "alternativeHeatpumpPower" || s.Key == "alternativeHeaterPower")
            .Select(s => (long?)s.Time).MinAsync(token);
        // Seed persisted historical context so selecting a window inside a
        // DHW-origin defrost cannot silently relabel that defrost as heat.
        var seed = await DiagnosticSeed(db, first, token);
        string? lastMode = seed.Time is null ? null : seed.Valve == 1 ? "dhw" : seed.Mode is 1 or 5 or 7 ? "cooling" : "heat";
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
                var evidence = frame.Time < provenanceFrom ? previousProvenance : provenance;
                if (evidence is not null) observation = evidence.Resolve(observation, frame);
                observation = ConfirmedPowerProfiles.Resolve(observation, confirmedProfiles);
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
        await foreach (var frame in PowerFrames(keys, first, successor ?? horizon, token, db, schedule))
        {
            if (resolveSources && frame.Time >= provenanceUntil) {
                // Keep old pending evidence separately across arbitrarily long
                // outages; never materialize the missing months between them.
                previousProvenance = provenance;
                provenanceFrom = Math.Max(0, frame.Time - CompressorRunTracker.GapToleranceSeconds - schedule.MaximumSeconds);
                provenanceUntil = frame.Time + 5 * 86400;
                provenance = await LegacyEfficiencySources.Load(db, provenanceFrom, provenanceUntil, token);
            }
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

    private sealed record ModeSeed(long? Time, double? Valve, double? Mode);
    private static async Task<ModeSeed> DiagnosticSeed(HistoryDb db, long first, CancellationToken token)
    {
        // Match a phase that actually updates lastMode in the stream. A valve
        // recorded inside a compressor outage must not change a later defrost's
        // origin merely because a day/window boundary was selected.
        var prior = await (from valve in db.Samples
            join compressor in db.Samples on valve.Time equals compressor.Time
            where valve.Key == "threeWayValveState" && compressor.Key == "compressorFrequency"
                && valve.Time < first && valve.Quality == 1 && !valve.Retained && (valve.Value == 0 || valve.Value == 1)
                && compressor.Quality == 1 && !compressor.Retained && compressor.Value != null
                && !db.Samples.Any(thaw => thaw.Time == valve.Time && thaw.Key == "defrostState"
                    && thaw.Quality == 1 && !thaw.Retained && thaw.Value == 1)
            orderby valve.Time descending
            select new { valve.Time, Valve = valve.Value, Mode = db.Samples
                .Where(mode => mode.Time == valve.Time && mode.Key == "operatingMode"
                    && mode.Quality == 1 && !mode.Retained && mode.Value >= 0 && mode.Value <= 8)
                .Select(mode => mode.Value).FirstOrDefault() }).FirstOrDefaultAsync(token);
        return prior is null ? new(null, null, null) : new(prior.Time, prior.Valve, prior.Mode);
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
