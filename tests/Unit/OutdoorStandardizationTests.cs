using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class OutdoorStandardizationTests
{
    private static OutdoorEnergy Energy(double? heat, double? input, long seconds = 7200) => new(heat, input, 0, 0, 0, seconds, 30, 0, 24);
    private static OutdoorEfficiencyResult Profile(params (double Temperature, double Heat, double Input, int Days)[] values)
    {
        var bins = values.Select(v => new OutdoorBin("local", v.Temperature, v.Temperature + 2, v.Days,
            7200, Energy(v.Heat, v.Input), [])).ToArray();
        var total = Energy(values.Sum(v => v.Heat), values.Sum(v => v.Input), 7200 * values.Length) with {
            DerivedSeconds = 30 * values.Length, Intervals = 24 * values.Length
        };
        var day = new OutdoorDay("2026-01-01", 0, 86400, 1, 86400, 288, true, total.Seconds, 0, 0,
            [new("local", total.Seconds, total, Energy(null, null, 0), Energy(null, null, 0) with { Complete = false })], []);
        return new(0, 86400, 86400, 86400, total.Seconds, 0, 0, 0, total, Energy(null, null, 0),
            Energy(null, null, 0), [new("local", "alternative-mqtt", "1", 0, 86400)], bins, [day]);
    }
    private static OutdoorStandardization Compare(OutdoorEfficiencyResult a, OutdoorEfficiencyResult b) =>
        Assert.Single(OutdoorComparisonResult.Create(a, b).Standardizations);

    [Fact]
    public void SameClassEfficienciesRemoveDistributionBiasAndUseHarmonicRatio()
    {
        var a = Profile((0, 100, 50, 7), (2, 300, 75, 7));
        var b = Profile((0, 300, 150, 7), (2, 100, 25, 7));
        var r = Compare(a, b);
        Assert.True(r.Ready); Assert.Empty(r.Reasons);
        Assert.Equal(3.2, r.A.Measured.PerformanceFactor!.Value, 10);
        Assert.Equal(16d / 7, r.B.Measured.PerformanceFactor!.Value, 10);
        Assert.All(r.Classes, c => Assert.Equal(.5, c.ReferenceWeight!.Value, 10));
        Assert.Equal(8d / 3, r.A.StandardizedPerformanceFactor!.Value, 10);
        Assert.Equal(r.A.StandardizedPerformanceFactor, r.B.StandardizedPerformanceFactor);
        Assert.Equal(37.5, r.A.ReferenceElectricalKwh!.Value, 10);
        Assert.Equal(0, r.ReferenceElectricalChangePercent!.Value, 10);
        Assert.Equal(a.Classed, OutdoorComparisonResult.Create(a, b).A.Classed);
    }

    [Fact]
    public void SwappingWindowsPreservesWeightsAndExchangesResultsWithoutLengthWeighting()
    {
        var a = Profile((0, 100, 50, 7), (2, 300, 75, 7));
        var b = Profile((0, 600, 150, 14), (2, 200, 25, 14));
        var ab = Compare(a, b); var ba = Compare(b, a);
        Assert.Equal(ab.Classes.Select(c => c.ReferenceWeight), ba.Classes.Select(c => c.ReferenceWeight));
        Assert.Equal(ab.A, ba.B); Assert.Equal(ab.B, ba.A);
        Assert.Equal(-50, ab.ReferenceElectricalChangePercent!.Value, 10);
        Assert.Equal(100, ba.ReferenceElectricalChangePercent!.Value, 10);
    }

    [Theory]
    [InlineData(7, 0.5, true)]
    [InlineData(6, 0.5, false)]
    [InlineData(7, 0.499, false)]
    public void ClassEligibilityHonorsDaysAndMinimumEnergy(int days, double input, bool eligible)
    {
        var r = Compare(Profile((0, 1, input, days), (2, 1, 1, 7)), Profile((0, 1, 1, 7), (2, 1, 1, 7)));
        Assert.Equal(eligible, r.Classes[0].Eligible);
        Assert.Equal(eligible, r.Ready);
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(20.001, false)]
    public void CommonSupportRequiresEightyPercentOfBothHeatAndElectricity(double excludedHeat, bool ready)
    {
        var r = Compare(Profile((0, 40, 10, 7), (2, 40, 10, 7), (4, excludedHeat, 5, 6)),
            Profile((0, 40, 10, 7), (2, 40, 10, 7)));
        Assert.Equal(ready, r.Ready);
        Assert.Equal(.8, r.A.ElectricalCoverage!.Value, 10);
        Assert.Equal(excludedHeat, r.A.Excluded.ThermalKwh!.Value, 10);
        Assert.Equal(80 / (80 + excludedHeat), r.A.HeatCoverage!.Value, 10);
        if (!ready) { Assert.Contains("heatCoverageA", r.Reasons); Assert.Null(r.A.StandardizedPerformanceFactor); }
    }

    [Fact]
    public void ElectricityWithoutHeatCannotDisappearBehindGoodCommonCoverage()
    {
        var a = Profile((0, 100, 25, 7), (2, 100, 25, 7), (4, 0, .1, 7));
        var r = Compare(a, Profile((0, 100, 25, 7), (2, 100, 25, 7)));
        Assert.False(r.Ready); Assert.Contains("zeroHeatA", r.Reasons);
        Assert.True(r.A.ElectricalCoverage > .99); Assert.Equal(.1, r.A.Excluded.ElectricalKwh!.Value, 10);
        Assert.Null(r.A.StandardizedPerformanceFactor); Assert.Null(r.Classes[0].ReferenceWeight);
    }

    [Fact]
    public void SingleClassAndDifferentSourcesDoNotProduceStandardizedDelta()
    {
        var a = Profile((0, 100, 25, 7));
        Assert.Contains("insufficientClasses", Compare(a, a).Reasons);
        var b = a with { Sources = [a.Sources[0] with { Generation = "2" }] };
        var r = OutdoorComparisonResult.Create(a, b);
        Assert.Equal(2, r.Standardizations.Count);
        Assert.All(r.Standardizations, s => { Assert.False(s.Ready); Assert.Contains("sourceMissing", s.Reasons); });
    }

    [Fact]
    public void IncompleteAndUnclassifiedEnergyAndOutagesRemainSeparateFromReference()
    {
        var a = Profile((0, 100, 25, 7), (2, 100, 25, 7));
        var day = a.Days[0]; var source = day.Sources[0];
        a = a with { SystemOutageSeconds = 600, UnknownStateSeconds = 900,
            Days = [day with { Sources = [source with {
                Unclassified = Energy(30, 10, 300), Incomplete = Energy(null, 99, 600) with { Complete = false }
            }] }] };
        var r = Compare(a, a);
        Assert.True(r.Ready); Assert.Contains("dataGaps", r.Limitations);
        Assert.Contains("incompleteEnergy", r.Limitations); Assert.Contains("unclassifiedEnergy", r.Limitations);
        Assert.Equal(50, r.A.Measured.ElectricalKwh); Assert.Equal(1, r.A.ElectricalCoverage);
        Assert.Equal(99, r.A.Incomplete.ElectricalKwh); Assert.Null(r.A.Incomplete.ThermalKwh);
        Assert.Null(r.A.Incomplete.PerformanceFactor); Assert.Equal(10, r.A.Unclassified.ElectricalKwh);
        Assert.Null(r.A.Unclassified.PerformanceFactor);
        Assert.Equal(4, r.A.StandardizedPerformanceFactor); Assert.Equal(60, r.A.Common.DerivedSeconds);
    }

    [Fact]
    public void ElectricityCoverageAloneCanBlockAnOtherwiseSupportedHeatComparison()
    {
        var r = Compare(Profile((0, 100, 25, 7), (2, 100, 25, 7), (4, 1, 13, 6)),
            Profile((0, 100, 25, 7), (2, 100, 25, 7)));
        Assert.True(r.A.HeatCoverage > .99); Assert.False(r.Ready);
        Assert.Equal(new[] { "electricalCoverageA" }, r.Reasons);
    }

    [Fact]
    public void SupportedSourceRemainsReadyWhenAnotherSourceIsOnlyOnOneSideAndLocalIdsDiffer()
    {
        var a = Profile((0, 100, 25, 7), (2, 100, 25, 7));
        var b = a with { Sources = [a.Sources[0] with { Id = "different-local-id" }],
            Bins = a.Bins.Select(bin => bin with { SourceId = "different-local-id" }).ToArray(),
            Days = a.Days.Select(d => d with { Sources = d.Sources.Select(s => s with { SourceId = "different-local-id" }).ToArray() }).ToArray() };
        a = a with { Sources = [.. a.Sources, a.Sources[0] with { Id = "one-sided", Generation = "2" }] };
        var r = OutdoorComparisonResult.Create(a, b);
        Assert.True(r.Standardizations[0].Ready); Assert.False(r.Standardizations[1].Ready);
        Assert.Contains("sourceMissing", r.Standardizations[1].Reasons);
        using var c = new CancellationTokenSource(); c.Cancel();
        Assert.Throws<OperationCanceledException>(() => OutdoorComparisonResult.Create(a, b, c.Token));
    }

    [Fact]
    public void UnassignableEnergyLimitsTheRecordedScopeWithoutAttributingItToEverySource()
    {
        var a = Profile((0, 100, 25, 7), (2, 100, 25, 7));
        a = a with { Days = [a.Days[0] with { UnassignedIncomplete = Energy(null, 10, 300) with { Complete = false } }] };
        var r = Compare(a, a);
        Assert.True(r.Ready); Assert.Contains("dataGaps", r.Limitations);
        Assert.Equal(50, r.A.Measured.ElectricalKwh); Assert.Null(r.A.Incomplete.ElectricalKwh);
    }

    [Fact]
    public void ZeroEnergyClassedIntervalsKeepTheirDurationOutsideReferenceWithoutDoubleCounting()
    {
        var a = Profile((0, 100, 25, 7), (2, 100, 25, 7));
        var day = a.Days[0]; var source = day.Sources[0];
        a = a with { Days = [day with { Sources = [source with {
            Classed = source.Classed with { Seconds = 14430, DerivedSeconds = 90, StandbyKwh = .01 }
        }] }] };
        var r = Compare(a, a);
        Assert.True(r.Ready); Assert.Equal(30, r.A.Excluded.Seconds);
        Assert.Equal(30, r.A.Excluded.DerivedSeconds);
        Assert.Equal(r.A.Measured.Seconds, r.A.Common.Seconds + r.A.Excluded.Seconds);
        Assert.Equal(r.A.Measured.DerivedSeconds, r.A.Common.DerivedSeconds + r.A.Excluded.DerivedSeconds);
        Assert.Equal(0, r.A.Excluded.ElectricalKwh); Assert.Equal(.01, r.A.Excluded.StandbyKwh);
    }
}
