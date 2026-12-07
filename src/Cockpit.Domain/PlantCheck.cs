namespace Cockpit.Domain;

public sealed record HeaterSignalEvidence(long CoveredSeconds, long ActiveSeconds, long DefrostSeconds,
    long HeatingSeconds, long HotWaterSeconds, long UnclassifiedActiveSeconds, long? FirstActive, long? LastActive)
{
    public long ExpectedSeconds { get; init; }
    public long UnknownSeconds => Math.Max(0, ExpectedSeconds - CoveredSeconds);
}

// Integrate only recorded flag slots. Meter baseline power never proves heater use.
public sealed class HeaterSignalAnalysis(long from, long to)
{
    private DiagnosticFrame? previous;
    private long covered, active, defrost, heat, water, other;
    private long? first, last;
    private HeaterSignalEvidence? result;

    public void Observe(DiagnosticFrame row)
    {
        if (result is not null) return;
        if (previous is { } before) Add(before, row.Energy.Time);
        previous = row;
    }

    private void Add(DiagnosticFrame row, long next)
    {
        var start = Math.Max(from, row.Energy.Time);
        var end = Math.Min(to, Math.Min(next, row.Energy.ExpectedNext));
        if (end <= start || row.HeaterOn is null) return;
        covered += end - start;
        if (row.HeaterOn != true) return;
        active += end - start;
        first ??= start; last = end;
        switch (row.Phase) {
            case "defrost": defrost += end - start; break;
            case "heating": heat += end - start; break;
            case "hotWater": water += end - start; break;
            default: other += end - start; break;
        }
    }

    public HeaterSignalEvidence Finish()
    {
        if (result is not null) return result;
        if (previous is { } final) Add(final, to);
        return result = new(covered, active, defrost, heat, water, other, first, last) { ExpectedSeconds = to - from };
    }
}

public sealed record PlantFinding(string RuleId, string MethodVersion, string Status, string ReasonCode,
    long From, long To, long CoveredSeconds, long ExpectedSeconds, string MetricKey);
public sealed record PlantRuntimeEvidence(long SystemOutageSeconds, long DerivedRuntimeSeconds,
    long UnknownOperatingSeconds, long UnknownCompressorSeconds);
public sealed record PlantCheckResult(long From, long To, IReadOnlyList<PlantFinding> Findings,
    ShortCycleFinding Cycling, PlantRuntimeEvidence Runtime, PeriodEfficiencyResult Energy, HeaterSignalEvidence Heater)
{
    public string MethodVersion => "plant-check-v2";
    public ObservedOperationEvidence Operation { get; init; } = new(0, 0, 0, 600);
}

public static class PlantCheckAnalysis
{
    public static PlantCheckResult Evaluate(long from, long to, CycleResult cycles,
        PeriodEfficiencyResult energy, HeaterSignalEvidence heater, ObservedOperationEvidence? operation = null)
    {
        var cycling = cycles.ShortCycling;
        var expected = to - from;
        var runtimeStatus = cycling.CoveredSeconds == 0 ? "notAssessable"
            : cycling.CoveredSeconds < expected || cycles.DerivedRuntimeSeconds > 0 || cycles.SystemOutageSeconds > 0 ? "partial" : "normal";
        var energyStatus = energy.ValidSeconds == 0 ? "notAssessable"
            : energy.ValidSeconds < expected || energy.Combined?.UnmeasuredAuxiliarySeconds > 0
                || energy.Combined?.DerivedModeSeconds > 0 ? "partial" : "normal";
        var heaterStatus = heater.ActiveSeconds > 0 ? "observed" : heater.CoveredSeconds == 0 ? "notAssessable"
            : heater.CoveredSeconds < expected ? "partial" : "normal";
        var cycleStatus = cycling.Status switch { "attention" => "attention", "noShortRuns" => "normal",
            "observedShortRuns" => "observed", "partialData" => "partial", _ => "notAssessable" };
        var sustained = operation?.SustainedOperation == true && cycling.ShortRuns == 0 && cycling.Status != "attention"
            && cycling.CoveredSeconds > 0;
        if (sustained) cycleStatus = cycling.CoveredSeconds < expected || operation!.UnknownSeconds > 0 ? "partial" : "normal";
        PlantFinding[] findings = [
            new(cycling.RuleId, cycling.MethodVersion, cycleStatus, sustained ? "observedContinuousOperation" : cycling.ReasonCode,
                sustained ? from : cycling.AssessmentFrom, sustained ? to : cycling.AssessmentTo,
                cycling.CoveredSeconds, cycling.ExpectedSeconds, "compressorFrequency"),
            new("recorded-runtime-coverage", "1", runtimeStatus, runtimeStatus == "normal" ? "complete" : "missingOrDerived",
                from, to, cycling.CoveredSeconds, expected, "compressorFrequency"),
            new("recorded-energy-coverage", energy.MethodVersion, energyStatus, energyStatus == "normal" ? "complete" : "incompleteBalance",
                from, to, energy.ValidSeconds, expected, "heatPowerProduction"),
            new("recorded-heater-use", "1", heaterStatus, heater.ActiveSeconds > 0 ? "signalActive" : heaterStatus == "normal" ? "signalOff" : "missingSignal",
                from, to, heater.CoveredSeconds, expected, "internalHeaterState")
        ];
        return new(from, to, findings.OrderBy(f => Rank(f.Status)).ToArray(), cycling,
            new(cycles.SystemOutageSeconds, cycles.DerivedRuntimeSeconds, cycles.UnknownOperatingSeconds, cycles.UnknownCompressorSeconds),
            energy, heater) { Operation = operation ?? new(0, 0, 0, cycling.MinimumRunSeconds) };
    }

    private static int Rank(string status) => status switch { "attention" => 0, "partial" => 1, "notAssessable" => 2, "observed" => 3, _ => 4 };
}
