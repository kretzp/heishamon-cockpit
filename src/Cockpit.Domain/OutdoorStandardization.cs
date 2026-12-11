namespace Cockpit.Domain;

public sealed record OutdoorStandardizationClass(double LowerC, double UpperC,
    IReadOnlyList<string> AReasons, IReadOnlyList<string> BReasons, double? ReferenceWeight)
{
    public bool Eligible => AReasons.Count == 0 && BReasons.Count == 0;
}
public sealed record OutdoorStandardizationSide(OutdoorEnergy Measured, OutdoorEnergy Common, OutdoorEnergy Excluded,
    OutdoorEnergy Unclassified, OutdoorEnergy Incomplete, long ObservedHeatingSeconds,
    double? HeatCoverage, double? ElectricalCoverage, double? StandardizedPerformanceFactor, double? ReferenceElectricalKwh);
public sealed record OutdoorStandardization(string SourceId, OutdoorStandardizationSide A, OutdoorStandardizationSide B,
    IReadOnlyList<OutdoorStandardizationClass> Classes, IReadOnlyList<string> Reasons, IReadOnlyList<string> Limitations)
{
    public bool Ready => Reasons.Count == 0;
    public double ReferenceThermalKwh => 100;
    public double? ReferenceElectricalChangePercent => Ready && A.ReferenceElectricalKwh > 0 && B.ReferenceElectricalKwh is { } b
        ? (b / A.ReferenceElectricalKwh.Value - 1) * 100 : null;
    public string MethodVersion => "outdoor-standardization-v1";
}

// Reweight measured class ratios to an identical, symmetric heat distribution.
// No energy is imputed; incomplete pairs and unsupported classes stay separate.
public static class OutdoorStandardizationAnalysis
{
    public const int MinimumDays = 7;
    public const int MinimumClasses = 2;
    public const double MinimumCoverage = .8;

    public static OutdoorStandardization Create(OutdoorComparisonSource source, OutdoorEfficiencyResult a, OutdoorEfficiencyResult b)
    {
        var binsA = a.Bins.Where(x => x.SourceId == source.AId).ToDictionary(x => x.LowerC);
        var binsB = b.Bins.Where(x => x.SourceId == source.BId).ToDictionary(x => x.LowerC);
        var classes = binsA.Keys.Union(binsB.Keys).Order().Select(lower => new OutdoorStandardizationClass(lower, lower + 2,
            ClassReasons(binsA.GetValueOrDefault(lower)), ClassReasons(binsB.GetValueOrDefault(lower)), null)).ToArray();
        var common = classes.Where(x => x.Eligible).Select(x => x.LowerC).ToHashSet();
        var sideA = Side(a, source.AId, binsA, common); var sideB = Side(b, source.BId, binsB, common);
        var reasons = new List<string>();
        if (source.AId is null || source.BId is null) reasons.Add("sourceMissing");
        if (a.SourceLimitSeconds > 0 || b.SourceLimitSeconds > 0) reasons.Add("sourceLimit");
        if (binsA.Values.Any(ZeroHeat)) reasons.Add("zeroHeatA");
        if (binsB.Values.Any(ZeroHeat)) reasons.Add("zeroHeatB");
        if (common.Count < MinimumClasses) reasons.Add("insufficientClasses");
        CoverageReasons(sideA, "A", reasons); CoverageReasons(sideB, "B", reasons);
        if (reasons.Count == 0)
        {
            classes = classes.Select(c => c.Eligible ? c with { ReferenceWeight =
                (binsA[c.LowerC].Energy.ThermalKwh!.Value / sideA.Common.ThermalKwh!.Value +
                 binsB[c.LowerC].Energy.ThermalKwh!.Value / sideB.Common.ThermalKwh!.Value) / 2 } : c).ToArray();
            sideA = Standardize(sideA, binsA, classes); sideB = Standardize(sideB, binsB, classes);
        }
        var limitations = new List<string>();
        if (a.SystemOutageSeconds > 0 || b.SystemOutageSeconds > 0 || a.UnknownStateSeconds > 0 || b.UnknownStateSeconds > 0 ||
            a.Days.Concat(b.Days).Any(d => d.UnassignedIncomplete?.Seconds > 0) ||
            sideA.Measured.Seconds < sideA.ObservedHeatingSeconds || sideB.Measured.Seconds < sideB.ObservedHeatingSeconds)
            limitations.Add("dataGaps");
        if (sideA.Unclassified.Seconds > 0 || sideB.Unclassified.Seconds > 0) limitations.Add("unclassifiedEnergy");
        if (sideA.Incomplete.Seconds > 0 || sideB.Incomplete.Seconds > 0) limitations.Add("incompleteEnergy");
        if (sideA.Common.DerivedSeconds > 0 || sideB.Common.DerivedSeconds > 0) limitations.Add("inferredMode");
        return new(source.Id, sideA, sideB, classes, reasons, limitations);
    }

    private static bool ZeroHeat(OutdoorBin bin) => bin.Energy.Complete && bin.Energy.ThermalKwh == 0 && bin.Energy.ElectricalKwh > 0;
    private static string[] ClassReasons(OutdoorBin? bin)
    {
        if (bin is null) return ["missingClass"];
        var reasons = new List<string>();
        if (bin.HeatingDays < MinimumDays) reasons.Add("smallSample");
        if (bin.Energy.ThermalKwh is not > 0) reasons.Add("noHeat");
        if (bin.Energy.PerformanceFactor is null) reasons.Add("insufficientEnergy");
        return reasons.ToArray();
    }
    private static void CoverageReasons(OutdoorStandardizationSide side, string label, List<string> reasons)
    {
        if (side.HeatCoverage is null || side.HeatCoverage + 1e-12 < MinimumCoverage) reasons.Add("heatCoverage" + label);
        if (side.ElectricalCoverage is null || side.ElectricalCoverage + 1e-12 < MinimumCoverage) reasons.Add("electricalCoverage" + label);
    }
    private static OutdoorStandardizationSide Side(OutdoorEfficiencyResult profile, string? id,
        Dictionary<double, OutdoorBin> bins, HashSet<double> common)
    {
        var days = profile.Days.SelectMany(d => d.Sources).Where(s => s.SourceId == id).ToArray();
        var measured = Sum(days.Select(d => d.Classed));
        var included = Sum(bins.Values.Where(b => common.Contains(b.LowerC)).Select(b => b.Energy));
        // Days retain zero-energy classed intervals which do not create a bin.
        var excluded = Difference(measured, included);
        return new(measured, included, excluded, Sum(days.Select(d => d.Unclassified)) with { RatioAllowed = false }, Sum(days.Select(d => d.Incomplete), false),
            days.Sum(d => d.ObservedHeatingSeconds), Coverage(included.ThermalKwh, measured.ThermalKwh),
            Coverage(included.ElectricalKwh, measured.ElectricalKwh), null, null);
    }
    private static double? Coverage(double? part, double? total) => total > 0 ? (part ?? 0) / total : null;
    private static OutdoorEnergy Difference(OutdoorEnergy all, OutdoorEnergy included)
    {
        static double? Subtract(double? total, double? part) => total.HasValue ? Math.Max(0, total.Value - (part ?? 0)) : null;
        return new(Subtract(all.ThermalKwh, included.ThermalKwh), Subtract(all.ElectricalKwh, included.ElectricalKwh),
            Subtract(all.AuxiliaryKwh, included.AuxiliaryKwh), Subtract(all.StandbyKwh, included.StandbyKwh),
            Subtract(all.DefrostKwh, included.DefrostKwh), Math.Max(0, all.Seconds - included.Seconds),
            Math.Max(0, all.DerivedSeconds - included.DerivedSeconds), Math.Max(0, all.DefrostSeconds - included.DefrostSeconds),
            Math.Max(0, all.Intervals - included.Intervals));
    }
    private static OutdoorStandardizationSide Standardize(OutdoorStandardizationSide side, Dictionary<double, OutdoorBin> bins,
        IEnumerable<OutdoorStandardizationClass> classes)
    {
        var input = 100 * classes.Where(c => c.ReferenceWeight.HasValue).Sum(c =>
            c.ReferenceWeight!.Value * bins[c.LowerC].Energy.ElectricalKwh!.Value / bins[c.LowerC].Energy.ThermalKwh!.Value);
        return side with { ReferenceElectricalKwh = input, StandardizedPerformanceFactor = 100 / input };
    }
    private static OutdoorEnergy Sum(IEnumerable<OutdoorEnergy> values, bool complete = true)
    {
        var all = values.ToArray();
        double? Add(Func<OutdoorEnergy, double?> select) => all.Any(x => select(x).HasValue) ? all.Sum(x => select(x) ?? 0) : null;
        return new(Add(x => x.ThermalKwh), Add(x => x.ElectricalKwh), Add(x => x.AuxiliaryKwh), Add(x => x.StandbyKwh),
            Add(x => x.DefrostKwh), all.Sum(x => x.Seconds), all.Sum(x => x.DerivedSeconds), all.Sum(x => x.DefrostSeconds),
            all.Sum(x => x.Intervals)) { Complete = complete };
    }
}
