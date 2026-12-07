using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class HeaterCheckTests
{
    private static DiagnosticFrame F(long t, bool? on = true, bool? defrost = false, double aux = 1000) =>
        new(new(t, t + 300, "heat", 4, "alternative-mqtt", "1", 1000, 4000, t + 300, null) { AuxiliaryWatts = aux },
            "heating", 40, false, on, true) { ReportedDefrost = defrost, OutsideTemperatureC = 5, AuxiliaryMeasured = true };

    [Fact]
    public void HeaterEnergySeparatesFlagOffDefrostAndUnknownWithoutChangingInput()
    {
        var a = new HeaterEnergyAnalysis(0, 1200);
        a.Observe(F(0)); a.Observe(F(300, false)); a.Observe(F(600, true, true));
        a.Observe(F(900, null)); a.Observe(F(1200));
        var r = a.Finish();
        Assert.Equal(1200, r.PairSeconds); Assert.Equal(900, r.KnownSeconds);
        Assert.Equal(1d / 12, r.ProvenKwh, 10); Assert.Equal(1d / 12, r.DefrostKwh, 10);
        Assert.Equal(1d / 12, r.OffSignalKwh, 10); Assert.Equal(1d / 12, r.UnclassifiedKwh, 10);
        Assert.Equal(2d / 3, r.InputKwh, 10);
    }

    [Fact]
    public void AFlagWithoutAMeterNeverSuppliesHeaterEnergy()
    {
        var a = new HeaterEnergyAnalysis(0, 300);
        a.Observe(F(0) with { AuxiliaryMeasured = false }); a.Observe(F(300));
        Assert.Equal(0, a.Finish().PairSeconds);
    }

    [Theory]
    [InlineData(4.9, 2000, "notAssessable")]
    [InlineData(5.0, 2000, "attention")]
    [InlineData(5.0, 10, "notAssessable")]
    public void MildDayThresholdAndEarlyWarning(double temperature, double aux, string status)
    {
        var a = new MildHeaterAnalysis([new("2026-01-01", 0, 86400)]);
        for (long t = 0; t <= 86400; t += 300) a.Observe(F(t, aux: aux) with { OutsideTemperatureC = temperature });
        Assert.Equal(status, a.Finish().Status);
    }

    [Fact]
    public void ThreeMildHeatingDaysBelowThresholdCanBePositive()
    {
        var a = new MildHeaterAnalysis([new("a",0,86400),new("b",86400,172800),new("c",172800,259200)]);
        for (long t = 0; t <= 259200; t += 300) a.Observe(F(t, false, aux: 20));
        var r = a.Finish(); Assert.Equal("normal", r.Status); Assert.Equal(3, r.AssessedHeatingDays);
        Assert.Equal(0, r.ProvenKwh); Assert.True(r.OffSignalKwh > 0);
    }

    [Fact]
    public void MissingTemperaturesCannotMakeAMildDayOrAHeaterWarning()
    {
        var a = new MildHeaterAnalysis([new("a",0,86400)]);
        for (long t = 0; t <= 86400; t += 300) a.Observe(F(t, aux: 9000) with { OutsideTemperatureC = null });
        Assert.Equal("notAssessable", a.Finish().Status); Assert.Equal(0, a.Finish().ProvenKwh);
    }

    private static DhwCharge C() => new(0, 300, 300, 300, true, true, false, false, false,
        "partial", "normal", "notReported", true, null, null, null, null,
        new("dhw", 1, 3, 3, 300, 300, "available"), ["alternative-mqtt:1"]);
    private static HeaterEnergyEvidence E(double input = 1, double aux = 0.1) => new(300, 300, 0, input, aux, 0.2, 0, 0, 0, ["alternative-mqtt:1"]);

    [Theory]
    [InlineData(9, .1, "notAssessable")]
    [InlineData(10, .0999, "normal")]
    [InlineData(10, .1, "normal")]
    [InlineData(10, .1001, "attention")]
    public void NormalChargeCountAndShareThresholds(int count, double aux, string status)
    {
        var a = new DhwHeaterAnalysis(0, 3600);
        for (var i = 0; i < count; i++) a.Add(C(), E(aux: aux));
        Assert.Equal(status, a.Finish().Status);
    }

    [Theory]
    [InlineData(.0199, "notAssessable")]
    [InlineData(.02, "normal")]
    public void MinimumEnergyIsForTheWholeCohort(double perCharge, string status)
    {
        var a = new DhwHeaterAnalysis(0, 3600);
        for (var i = 0; i < 10; i++) a.Add(C(), E(perCharge, 0));
        Assert.Equal(status, a.Finish().Status);
    }

    [Fact]
    public void SterilizationOpenUnknownAndEnergyIncompleteChargesStayOutsideNormalShare()
    {
        var a = new DhwHeaterAnalysis(0, 3600);
        a.Add(C() with { SterilizationEvidence = "reported" }, E(aux: .9));
        a.Add(C() with { EndObserved = false }, E());
        a.Add(C() with { SterilizationEvidence = "unknown" }, E());
        a.Add(C(), E() with { PairSeconds = 270 });
        var r = a.Finish(); Assert.Equal(0, r.EligibleCharges); Assert.Equal(1, r.SterilizationCharges);
        Assert.Equal(3, r.ExcludedCharges); Assert.Equal(1, r.SterilizationKwh); Assert.Equal(0, r.InputKwh);
    }

    [Fact]
    public void ValidDerivedModesAndMissingTemperaturesDoNotExcludeCompleteElectricalEvidence()
    {
        var a = new DhwHeaterAnalysis(0, 3600);
        for (var i = 0; i < 110; i++) a.Add(C() with { Kind = "unknown", HasGap = true }, E() with { DerivedSeconds = 30 });
        var r = a.Finish(); Assert.Equal(110, r.EligibleCharges); Assert.Equal(3300, r.DerivedSeconds);
        Assert.Equal(10, r.SharePercent!.Value, 8);
    }

    [Fact]
    public void ShareUsesSumsAndKeepsDefrostInTheDenominator()
    {
        var a = new DhwHeaterAnalysis(0, 3600);
        for (var i = 0; i < 5; i++) { a.Add(C(), E(.5, .1)); a.Add(C(), E(9.5, .9)); }
        Assert.Equal(10, a.Finish().SharePercent!.Value, 8); Assert.Equal("normal", a.Finish().Status);
    }

    [Fact]
    public void SparseWeatherAndMissingIntervalsNeverSupplyTwentyHours()
    {
        var a = new MildHeaterAnalysis([new("a",0,86400)]);
        for (long t = 0; t <= 86400; t += 3600) a.Observe(F(t, aux: 9000));
        Assert.Equal("notAssessable", a.Finish().Status);
        Assert.Equal(24 * 300, a.Finish().Days[0].TemperatureSeconds);
    }

    [Fact]
    public void HotWaterHeaterAndDefrostNeverCountAsMildWeatherHeating()
    {
        var a = new MildHeaterAnalysis([new("a",0,86400)]);
        for (long t = 0; t <= 86400; t += 300) {
            var f = F(t, aux: 9000); a.Observe(f with { Energy = f.Energy with { Phase = "dhw" } });
        }
        Assert.Equal(0, a.Finish().ProvenKwh); Assert.Equal("notAssessable", a.Finish().Status);
        var b = new MildHeaterAnalysis([new("a",0,86400)]);
        for (long t = 0; t <= 86400; t += 300) b.Observe(F(t, true, true, 9000));
        Assert.Equal(0, b.Finish().ProvenKwh); Assert.True(b.Finish().DefrostKwh > 0);
    }
    [Theory]
    [InlineData(1.99, "notAssessable")]
    [InlineData(2.0, "attention")]
    public void WeatherEnergyThresholdIsInclusiveAndWorksWithStoppedCompressor(double kwh, string status)
    {
        var a = new MildHeaterAnalysis([new("a",0,86400)]);
        for (long t = 0; t <= 86400; t += 300) {
            var f = F(t, aux: kwh * 1000 / 24);
            a.Observe(f with { Energy = f.Energy with { Running = false, ThermalWatts = 0 }, CompressorRunning = false });
        }
        Assert.Equal(status, a.Finish().Status); Assert.Equal(kwh, a.Finish().ProvenKwh, 8);
    }

    [Fact]
    public void SourceChangesAndUnknownDefrostCannotGiveAnAllClear()
    {
        var a = new DhwHeaterAnalysis(0, 3600);
        for (var i = 0; i < 10; i++) a.Add(C(), E(aux: 0) with { Sources = ["alternative-mqtt:" + (i % 2 + 1)] });
        Assert.Null(a.Finish().SharePercent); Assert.Equal("sourceChanges", a.Finish().ReasonCode); Assert.Equal("notAssessable", a.Finish().Status);
        var b = new HeaterEnergyAnalysis(0, 300);
        b.Observe(F(0, true, null)); b.Observe(F(300));
        Assert.Equal(0, b.Finish().ProvenKwh); Assert.Equal(0, b.Finish().KnownSeconds);
        Assert.True(b.Finish().UnclassifiedKwh > 0);
    }

    [Fact]
    public void UnresolvedOperatingModeDoesNotFallBackToHeatingHeaterEnergy()
    {
        var a = new HeaterEnergyAnalysis(0, 300);
        a.Observe(F(0) with { Phase = "unknown" }); a.Observe(F(300));
        Assert.Equal(0, a.Finish().PairSeconds); Assert.Equal(0, a.Finish().ProvenKwh);
    }

}
