namespace Cockpit.Domain;

public sealed record DiagnosticFrame(EfficiencyObservation Energy, string Phase,
    double? TemperatureC, bool? Sterilization, bool? HeaterOn, bool? CompressorRunning)
{
    public bool? ReportedDefrost { get; init; }
    public double? OutsideTemperatureC { get; init; }
    public bool AuxiliaryMeasured { get; init; }
}

public sealed record DhwCharge(long From, long To, long DurationSeconds, long KnownSeconds,
    bool StartObserved, bool EndObserved, bool LeftClipped, bool RightClipped, bool HasGap,
    string Status, string Kind, string SterilizationEvidence, bool HeaterReported,
    double? StartTemperatureC, double? EndTemperatureC, double? MaximumTemperatureC,
    double? TemperatureRiseK, EfficiencyModeResult Energy, IReadOnlyList<string> Sources);

public sealed record DhwDiaryResult(long From, long To, int TotalCharges, int CompleteCharges,
    bool Truncated, IReadOnlyList<DhwCharge> Charges, double? ThermalKwh, double? ElectricalKwh,
    double? PerformanceFactor)
{
    public string MethodVersion => "dhw-charges-v1";
    public double MinimumElectricalKwh => DhwChargeAnalysis.MinimumElectricalKwh;
}

// Shares normalized operating modes and the period-energy integrator. A charge
// follows active DHW delivery, not compressor starts. Defrost does not split it.
public sealed class DhwChargeAnalysis(long from, long to, Action<DhwCharge, HeaterEnergyEvidence>? onCharge = null)
{
    public const double MinimumElectricalKwh = 0.2; // Wärmewacht charge_ratio.
    private const int DetailLimit = 100;
    private readonly Queue<DhwCharge> charges = new();
    private DiagnosticFrame? previous;
    private Charge? current;
    private int count, complete, withEnergy;
    private double heat, electricity;
    private bool finished;

    private sealed class Charge(long start, bool observed, long windowFrom, long windowTo)
    {
        public readonly long Start = start;
        public readonly bool StartObserved = observed;
        public readonly PeriodEfficiencyAnalysis Analysis = new(Math.Max(start, windowFrom), windowTo, MinimumElectricalKwh);
        public readonly HeaterEnergyAnalysis HeaterEnergy = new(Math.Max(start, windowFrom), windowTo);
        public long Known;
        public bool Gap, Sterilization, MissingSterilization, Heater;
        public double? StartTemperature, Maximum;
    }

    public void Observe(DiagnosticFrame row)
    {
        if (finished) return;
        var at = row.Energy.Time;
        if (previous is { } before && current is not null)
        {
            var duration = Math.Max(0, Math.Min(Math.Min(at, before.Energy.ExpectedNext), to)
                - Math.Max(before.Energy.Time, from));
            if (before.Phase is "hotWater" or "defrost") current.Known += duration;
            if (at > before.Energy.ExpectedNext)
            {
                if (at - before.Energy.ExpectedNext > CompressorRunTracker.GapToleranceSeconds)
                {
                    current.Gap = true;
                    Close(before.Energy.ExpectedNext, false, false, null);
                }
                else current.Gap = true;
            }
        }
        if (at >= to)
        {
            if (current is not null)
            {
                current.Analysis.Observe(row.Energy);
                current.HeaterEnergy.Observe(row);
                var observedEnd = at == to && EndsCharge(row) && !row.Energy.DerivedMode;
                Close(to, observedEnd, !observedEnd, observedEnd ? row.TemperatureC : null);
            }
            finished = true;
            return;
        }
        if (current is not null && row.Phase == "outage")
        {
            current.Analysis.Observe(row.Energy);
            current.HeaterEnergy.Observe(row);
            current.Gap = true;
            Close(at, false, false, null);
        }
        if (current is not null && EndsCharge(row))
        {
            current.Analysis.Observe(row.Energy);
            current.HeaterEnergy.Observe(row);
            Close(at, !row.Energy.DerivedMode, false, row.Energy.DerivedMode ? null : row.TemperatureC);
        }
        if (current is null && ActiveDhw(row))
        {
            var boundary = row.Phase == "hotWater" && previous is { } prior && prior.Energy.ExpectedNext == at
                && prior.Phase is "heating" or "cooling" or "hotWater" && !ActiveDhw(prior)
                && !prior.Energy.DerivedMode && !row.Energy.DerivedMode;
            current = new(at, boundary, from, to);
        }
        if (current is not null)
        {
            current.Analysis.Observe(row.Energy);
            current.HeaterEnergy.Observe(row);
            if (at >= from)
            {
                if (current.Start == at && current.StartObserved) current.StartTemperature = row.TemperatureC;
                if (row.TemperatureC is { } temp && double.IsFinite(temp))
                    current.Maximum = Math.Max(current.Maximum ?? temp, temp);
                current.Sterilization |= row.Sterilization == true;
                current.MissingSterilization |= row.Sterilization is null;
                current.Heater |= row.HeaterOn == true;
                current.Gap |= row.Phase is "unknown" or "gap" or "outage" || row.Energy.DerivedMode;
            }
        }
        previous = row;
    }

    public DhwDiaryResult Finish()
    {
        if (!finished && current is not null)
        {
            if (previous is { Phase: "hotWater" or "defrost" } last)
                current.Known += Math.Max(0, Math.Min(last.Energy.ExpectedNext, to) - Math.Max(last.Energy.Time, from));
            var lastEnd = previous?.Energy.ExpectedNext ?? from;
            current.Gap |= lastEnd < to;
            var longTail = to - lastEnd > CompressorRunTracker.GapToleranceSeconds;
            Close(longTail ? lastEnd : to, false, !longTail, null);
        }
        finished = true;
        return new(from, to, count, complete, count > DetailLimit, charges.Reverse().ToArray(),
            withEnergy > 0 ? heat : null, withEnergy > 0 ? electricity : null,
            heat > 0 && electricity >= MinimumElectricalKwh ? heat / electricity : null);
    }

    private static bool ActiveDhw(DiagnosticFrame row) => row.Phase == "defrost" && row.Energy.Phase == "dhw"
        || row.Phase == "hotWater" && (row.Energy.Running || row.Energy.AuxiliaryWatts > 0 || row.HeaterOn == true);

    private static bool EndsCharge(DiagnosticFrame row) => row.Phase is "heating" or "cooling"
        || row.Phase == "hotWater" && row.CompressorRunning == false
            && row.Energy.ThermalWatts == 0 && row.HeaterOn == false && !(row.Energy.AuxiliaryWatts > 0);

    private void Close(long end, bool observedEnd, bool clipped, double? endTemperature)
    {
        var charge = current!;
        current = null;
        var start = Math.Max(from, charge.Start);
        end = Math.Min(end, to);
        if (end <= start) return;
        var result = charge.Analysis.Finish(end);
        var energy = result.Modes.Single(m => m.Mode == "dhw");
        var boundaryComplete = charge.StartObserved && observedEnd && charge.Start >= from && !clipped && !charge.Gap;
        var status = clipped ? "open" : boundaryComplete && energy.Status is "available" or "insufficientEnergy"
            && energy.UnmeasuredAuxiliarySeconds == 0 && energy.ValidSeconds == end - start
            && charge.StartTemperature.HasValue && endTemperature.HasValue
                ? "complete" : "partial";
        var sterilization = charge.Sterilization ? "reported" : charge.MissingSterilization ? "unknown" : "notReported";
        var kind = charge.Sterilization ? "sterilization" : boundaryComplete && !charge.MissingSterilization ? "normal" : "unknown";
        var maximum = endTemperature is { } final ? Math.Max(charge.Maximum ?? final, final) : charge.Maximum;
        var item = new DhwCharge(start, end, end - start, charge.Known,
            charge.StartObserved && charge.Start >= from, observedEnd, charge.Start < from, clipped, charge.Gap,
            status, kind, sterilization, charge.Heater, charge.Start >= from ? charge.StartTemperature : null,
            endTemperature, maximum, charge.Start >= from && charge.StartTemperature is { } initial && maximum is { } top
                ? top - initial : null, energy,
            result.Sources.Select(s => s.ElectricalSource + ":" + s.Generation).ToArray());
        count++;
        onCharge?.Invoke(item, charge.HeaterEnergy.Finish());
        if (status == "complete") complete++;
        if (energy.ThermalKwh is { } h && energy.ElectricalKwh is { } e)
        { heat += h; electricity += e; withEnergy++; }
        if (charges.Count == DetailLimit) charges.Dequeue();
        charges.Enqueue(item);
    }
}
