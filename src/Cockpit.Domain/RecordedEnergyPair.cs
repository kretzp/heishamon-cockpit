namespace Cockpit.Domain;

// Original neighbours and left-endpoint attribution, shared by period and
// outdoor accounting. Right-hand mode/source changes do not discard the left.
internal static class RecordedEnergyPair
{
    public static bool Power(double? value) => value is >= 0 and <= 50000 && double.IsFinite(value.Value);
    public static string? DataExclusion(EfficiencyObservation a, EfficiencyObservation b)
    {
        var reason = a.ExclusionReason ?? (b.ExclusionReason == "unknown" ? null : b.ExclusionReason);
        if (reason is not null) return reason;
        return Power(a.ElectricalWatts) && Power(b.ElectricalWatts) && Power(a.ThermalWatts) && Power(b.ThermalWatts)
            && (a.AuxiliaryWatts is null || Power(a.AuxiliaryWatts)) && (b.AuxiliaryWatts is null || Power(b.AuxiliaryWatts))
            ? null : "invalidPower";
    }
}
