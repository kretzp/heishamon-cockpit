namespace Cockpit.Domain;

public static class CyclePhaseAssignment
{
    public static IReadOnlyList<CyclePhase> Assign(IReadOnlyList<CyclePhase> phases)
    {
        var result = phases.ToArray();
        for (var i = 0; i < phases.Count; i++)
        {
            if (phases[i].Phase is not ("unknown" or "gap")) continue;
            var first = i;
            while (i + 1 < phases.Count && phases[i + 1].Phase is "unknown" or "gap"
                && phases[i].To == phases[i + 1].From) i++;
            if (Math.Max(phases[i].To, phases[i].SourceTo) - Math.Min(phases[first].From, phases[first].SourceFrom)
                > CompressorRunTracker.GapToleranceSeconds)
            {
                for (var j = first; j <= i; j++)
                    result[j] = phases[j] with { Phase = "outage", OriginalPhase = phases[j].Phase };
                continue;
            }
            if (first == 0 || i + 1 == phases.Count) continue;
            var left = phases[first - 1].Phase;
            var right = phases[i + 1].Phase;
            if (!Active(left) || !Active(right)) continue;
            var assigned = left == right ? left : left == "defrost" ? right : right == "defrost" ? left : right;
            for (var j = first; j <= i; j++)
            {
                if (phases[j].RecordedDefrost)
                {
                    result[j] = phases[j] with { Phase = "defrost", Derived = true,
                        OriginalPhase = phases[j].Phase, AssignmentBasis = "recordedDefrost" };
                    continue;
                }
                // Only unclear sections may use thermal evidence, never known modes,
                // outages or defrost transitions. A hint must match a neighbouring mode.
                var thermal = left != "defrost" && right != "defrost" && phases[j].ThermalPhase is { } hint
                    && (hint == left || hint == right) ? phases[j].ThermalPhase : null;
                result[j] = phases[j] with { Phase = thermal ?? assigned, Derived = true,
                    OriginalPhase = phases[j].Phase, AssignmentBasis = thermal is not null ? "heatChannel" : left == right ? "sameMode"
                        : left == "defrost" || right == "defrost" ? "defrostTransition" : "followingMode" };
            }
        }
        return Array.AsReadOnly(result);
    }

    public static string? FromHeatChannels(double? heatingWatts, double? hotWaterWatts)
    {
        const double maximumThermalWatts = 50000;
        if (heatingWatts is > 0 and <= maximumThermalWatts && hotWaterWatts == 0) return "heating";
        if (hotWaterWatts is > 0 and <= maximumThermalWatts && heatingWatts == 0) return "hotWater";
        return null;
    }

    private static bool Active(string phase) => phase is "heating" or "hotWater" or "cooling" or "defrost";
}
