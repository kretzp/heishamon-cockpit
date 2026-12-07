namespace Cockpit.Domain;

public sealed record HeaterChargeExclusion(string Reason, int Count);
public sealed record DhwHeaterCheck(long From, long To, string Status, string ReasonCode, int EligibleCharges,
    int ExcludedCharges, int SterilizationCharges, double SterilizationKwh, double InputKwh, double ProvenKwh,
    double DefrostKwh, double OffSignalKwh, double? SharePercent, long DerivedSeconds,
    IReadOnlyList<HeaterChargeExclusion> Exclusions, IReadOnlyList<string> Sources)
{
    public HeaterSignalEvidence? Signal { get; init; }
    public string MethodVersion => "heater-normal-dhw-v1";
    public int MinimumCharges => 10;
    public double ThresholdPercent => 10;
    public double MinimumInputKwh => 0.2;
    public long ExcludedSeconds { get; init; }
    public int IncompleteSterilizationCharges { get; init; }
    public double SterilizationAuxiliaryKwh { get; init; }
    public double SterilizationDefrostKwh { get; init; }
}

public sealed class DhwHeaterAnalysis(long from, long to)
{
    private readonly Dictionary<string, int> excluded = [];
    private readonly HashSet<string> sources = [];
    private int eligible, sterilizations, incompleteSterilizations;
    private double input, proven, defrost, off, sterilizationEnergy, sterilizationAux, sterilizationDefrost;
    private long derived, excludedSeconds;

    public void Add(DhwCharge charge, HeaterEnergyEvidence energy)
    {
        if (charge.To < from || charge.To > to || charge.From >= to) return;
        if (!charge.StartObserved || !charge.EndObserved || charge.LeftClipped || charge.RightClipped)
        { Exclude("unobservedBoundary", charge.DurationSeconds); return; }
        if (charge.SterilizationEvidence == "reported")
        {
            sterilizations++;
            if (energy.PairSeconds == charge.DurationSeconds && energy.KnownSeconds == charge.DurationSeconds && energy.Sources.Count == 1)
            { sterilizationEnergy += energy.InputKwh; sterilizationAux += energy.ProvenKwh; sterilizationDefrost += energy.DefrostKwh; }
            else incompleteSterilizations++;
            return;
        }
        if (charge.SterilizationEvidence == "unknown") { Exclude("unknownSterilization", charge.DurationSeconds); return; }
        if (energy.PairSeconds != charge.DurationSeconds) { Exclude("missingMeterPairs", charge.DurationSeconds); return; }
        if (energy.KnownSeconds != charge.DurationSeconds) { Exclude("unknownHeaterOrDefrost", charge.DurationSeconds); return; }
        if (energy.Sources.Count != 1) { Exclude("sourceChanges", charge.DurationSeconds); return; }
        eligible++;
        input += energy.InputKwh; proven += energy.ProvenKwh; defrost += energy.DefrostKwh; off += energy.OffSignalKwh;
        derived += energy.DerivedSeconds;
        if (sources.Count < 64) sources.Add(energy.Sources[0]);
        else sources.Add("source-limit");
    }
    private void Exclude(string reason, long seconds)
    { excluded[reason] = excluded.GetValueOrDefault(reason) + 1; excludedSeconds += seconds; }

    public DhwHeaterCheck Finish()
    {
        var share = sources.Count == 1 && input > 0 && input + 1e-9 >= 0.2 ? 100 * proven / input : (double?)null;
        var exceeds = share > 10 + 1e-9;
        var status = sources.Count > 1 || eligible < 10 || share is null ? "notAssessable" : exceeds ? "attention" : "normal";
        var reason = sources.Count > 1 ? "sourceChanges" : eligible < 10 ? "tooFewCharges" : share is null ? "insufficientEnergy" : exceeds ? "shareExceeded" : "belowThreshold";
        return new(from, to, status, reason, eligible, excluded.Values.Sum(), sterilizations, sterilizationEnergy,
            input, proven, defrost, off, share, derived, excluded.Select(e => new HeaterChargeExclusion(e.Key, e.Value)).ToArray(), sources.Order().ToArray()) {
                ExcludedSeconds = excludedSeconds, IncompleteSterilizationCharges = incompleteSterilizations, SterilizationAuxiliaryKwh = sterilizationAux,
                SterilizationDefrostKwh = sterilizationDefrost
            };
    }
}

public sealed record HeaterChecksResult(MildHeaterCheck MildWeather, DhwHeaterCheck NormalDhw)
{
    public string MethodVersion => "heater-checks-v2";
}
