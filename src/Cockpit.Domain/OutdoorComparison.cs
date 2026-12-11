namespace Cockpit.Domain;

public sealed record OutdoorComparisonSource(string Id, string ElectricalSource, string Generation, string? AId, string? BId);
public sealed record OutdoorComparisonObservation(OutdoorBin Bin, double? MeanWeatherC, double? MinimumWeatherC,
    double? MaximumWeatherC, IReadOnlyList<string> Reasons);
public sealed record OutdoorComparisonClass(double LowerC, double UpperC,
    IReadOnlyList<OutdoorComparisonObservation> A, IReadOnlyList<OutdoorComparisonObservation> B);
public sealed record OutdoorComparisonResult(OutdoorEfficiencyResult A, OutdoorEfficiencyResult B,
    IReadOnlyList<OutdoorComparisonSource> Sources, IReadOnlyList<OutdoorComparisonClass> Classes,
    int OverlapDays, bool DifferentLengths)
{
    public string MethodVersion => "outdoor-comparison-v2";
    public IReadOnlyList<OutdoorStandardization> Standardizations { get; init; } = [];
    public static OutdoorComparisonResult Create(OutdoorEfficiencyResult a, OutdoorEfficiencyResult b, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var identities = a.Sources.Concat(b.Sources).Select(s => (s.ElectricalSource, s.Generation)).Distinct().ToArray();
        var sources = identities.Select((key, index) => new OutdoorComparisonSource("configuration-" + (index + 1), key.ElectricalSource, key.Generation,
            a.Sources.FirstOrDefault(s => (s.ElectricalSource, s.Generation) == key)?.Id,
            b.Sources.FirstOrDefault(s => (s.ElectricalSource, s.Generation) == key)?.Id)).ToArray();
        var classes = a.Bins.Concat(b.Bins).Select(x => x.LowerC).Distinct().Order().Select(lower =>
            new OutdoorComparisonClass(lower, lower + 2, Observations(a, lower), Observations(b, lower))).ToArray();
        return new(a, b, sources, classes, a.Days.Select(d => d.Date).Intersect(b.Days.Select(d => d.Date)).Count(), a.Days.Count != b.Days.Count) {
            Standardizations = sources.Select(source => {
                token.ThrowIfCancellationRequested();
                return OutdoorStandardizationAnalysis.Create(source, a, b);
            }).ToArray()
        };
    }
    private static OutdoorComparisonObservation[] Observations(OutdoorEfficiencyResult profile, double lower) =>
        profile.Bins.Where(b => b.LowerC == lower).Select(bin => {
            var days = profile.Days.Where(d => bin.Dates.Contains(d.Date)).ToArray();
            var temperatures = days.Select(d => d.MeanTemperatureC).OfType<double>().ToArray();
            var reasons = new List<string>();
            if (bin.Energy.PerformanceFactor is null) reasons.Add(bin.Energy.ThermalKwh == 0 ? "noHeat" : "insufficientEnergy");
            if (bin.SmallSample) reasons.Add("smallSample");
            if (bin.Energy.Seconds < bin.ObservedHeatingSeconds) reasons.Add("energyGaps");
            reasons.AddRange(bin.Flow?.ComparisonIssues ?? ["flowUnavailable"]);
            return new OutdoorComparisonObservation(bin, temperatures.Length > 0 ? temperatures.Average() : null,
                temperatures.Length > 0 ? temperatures.Min() : null, temperatures.Length > 0 ? temperatures.Max() : null, reasons);
        }).ToArray();
}
