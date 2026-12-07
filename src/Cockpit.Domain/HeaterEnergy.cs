namespace Cockpit.Domain;

public sealed record HeaterEnergyEvidence(long PairSeconds, long KnownSeconds, long DerivedSeconds,
    double InputKwh, double ProvenKwh, double DefrostKwh, double OffSignalKwh, double UnclassifiedKwh,
    double HeatingHeatKwh, IReadOnlyList<string> Sources);

internal sealed record HeaterInterval(DiagnosticFrame Frame, string Source)
{
    private static bool Power(double? value) => value is >= 0 and <= 50000 && double.IsFinite(value.Value);
    public static HeaterInterval? Create(DiagnosticFrame a, DiagnosticFrame b)
    {
        if (b.Energy.Time != a.Energy.ExpectedNext || !a.AuxiliaryMeasured || !b.AuxiliaryMeasured
            || a.Energy.ElectricalSource != "alternative-mqtt" || b.Energy.ElectricalSource != "alternative-mqtt"
            || a.Energy.Generation is null || a.Energy.Generation != b.Energy.Generation
            || a.Phase is not ("heating" or "hotWater" or "cooling" or "defrost")
            || a.Energy.Phase is not ("heat" or "dhw" or "cooling")
            || !Power(a.Energy.ElectricalWatts) || !Power(b.Energy.ElectricalWatts)
            || !Power(a.Energy.AuxiliaryWatts) || !Power(b.Energy.AuxiliaryWatts)) return null;
        return new(a, a.Energy.ElectricalSource + ":" + a.Energy.Generation);
    }
}

internal sealed class HeaterEnergyTotals(bool heatingOnly = false)
{
    private readonly HashSet<string> sources = [];
    private long pair, known, derived;
    private double input, proven, defrost, off, unclassified, heat;
    public void Add(HeaterInterval slice, long seconds)
    {
        if (seconds <= 0) return;
        var a = slice.Frame;
        var factor = seconds / 3600000d;
        var auxiliary = a.Energy.AuxiliaryWatts!.Value * factor;
        input += auxiliary + (a.Energy.Running || a.Energy.ThermalWatts > 0 ? a.Energy.ElectricalWatts!.Value * factor : 0);
        pair += seconds;
        if (a.Energy.DerivedMode) derived += seconds;
        if (sources.Count < 64 || sources.Contains(slice.Source)) sources.Add(slice.Source);
        else sources.Add("source-limit");
        if (a.Energy.Phase == "heat" && a.Energy.ThermalWatts is >= 0 and <= 50000) heat += a.Energy.ThermalWatts.Value * factor;
        var amount = !heatingOnly || a.Energy.Phase == "heat" ? auxiliary : 0;
        if (a.HeaterOn is null || a.ReportedDefrost is null) unclassified += amount;
        else
        {
            known += seconds;
            if (a.HeaterOn == false) off += amount;
            else if (a.ReportedDefrost == true) defrost += amount;
            else proven += amount;
        }
    }
    public HeaterEnergyEvidence Result() => new(pair, known, derived, input, proven, defrost, off, unclassified, heat, sources.Order().ToArray());
}

public sealed class HeaterEnergyAnalysis(long from, long to)
{
    private readonly HeaterEnergyTotals totals = new();
    private DiagnosticFrame? previous;
    public void Observe(DiagnosticFrame row)
    {
        if (previous is { } before && HeaterInterval.Create(before, row) is { } slice)
            totals.Add(slice, Math.Max(0, Math.Min(to, row.Energy.Time) - Math.Max(from, before.Energy.Time)));
        previous = row;
    }
    // No energy for an unpaired trailing sample. The caller supplies its observed
    // end boundary before finishing, as with the existing period integrator.
    public HeaterEnergyEvidence Finish() => totals.Result();
}
