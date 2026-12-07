using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class DhwChargeTests
{
    [Fact]
    public void HeatingToDhwWithoutCompressorStopFormsOneChargeWithRatioOfSums()
    {
        var result = Analyze(F(0, "heating"), F(30), F(60) with { TemperatureC = 45 }, F(90, "heating") with { TemperatureC = 48 });
        var charge = Assert.Single(result.Charges);
        Assert.Equal(30, charge.From); Assert.Equal(90, charge.To);
        Assert.Equal(60, charge.DurationSeconds); Assert.Equal(60, charge.KnownSeconds);
        Assert.Equal("complete", charge.Status); Assert.Equal("normal", charge.Kind);
        Assert.Equal(40, charge.StartTemperatureC); Assert.Equal(48, charge.EndTemperatureC);
        Assert.Equal(8, charge.TemperatureRiseK); Assert.Equal(2, charge.Energy.PerformanceFactor);
        Assert.Equal(0.2, charge.Energy.ElectricalKwh!.Value, 10);
    }

    [Fact]
    public void DefrostDoesNotSplitTheChargeAndMeasuredHeaterIsIncludedOnce()
    {
        var thaw = F(60, "defrost");
        thaw = thaw with { Energy = thaw.Energy with { AuxiliaryWatts = 1200, IsDefrost = true }, HeaterOn = true };
        var result = Analyze(F(0, "heating"), F(30), thaw, F(90), F(120, "heating"));
        var charge = Assert.Single(result.Charges);
        Assert.Equal(90, charge.DurationSeconds); Assert.True(charge.HeaterReported);
        Assert.Equal(0.01, charge.Energy.AuxiliaryElectricalKwh!.Value, 10);
        Assert.Equal(0.31, charge.Energy.ElectricalKwh!.Value, 10);
        Assert.Equal(0.11, charge.Energy.DefrostElectricalKwh!.Value, 10);
        Assert.Equal(0.6 / 0.31, charge.Energy.PerformanceFactor!.Value, 10);
    }

    [Fact]
    public void StandaloneDefrostAndTankStandbyDoNotCreateCharges()
    {
        var idle = F(60) with { CompressorRunning = false };
        idle = idle with { Energy = idle.Energy with { Running = false, ThermalWatts = 0, ElectricalWatts = 50 } };
        var thaw = F(30, "defrost");
        thaw = thaw with { Energy = thaw.Energy with { Phase = "heat" } };
        Assert.Empty(Analyze(F(0, "heating"), thaw, idle, idle with { Energy = idle.Energy with { Time = 90, ExpectedNext = 120 } }).Charges);
    }

    [Fact]
    public void MissingAuxiliaryAndTemperatureRemainUnknownWithoutFillingEnergy()
    {
        var row = F(30) with { TemperatureC = null, Sterilization = null };
        row = row with { Energy = row.Energy with { AuxiliaryWatts = null } };
        var charge = Assert.Single(Analyze(F(0, "heating"), row, F(60), F(90, "heating")).Charges);
        Assert.Null(charge.StartTemperatureC); Assert.Null(charge.TemperatureRiseK);
        Assert.Null(charge.Energy.AuxiliaryElectricalKwh);
        Assert.Equal(30, charge.Energy.UnmeasuredAuxiliarySeconds);
        Assert.Equal("unknown", charge.SterilizationEvidence); Assert.Equal("unknown", charge.Kind);
        Assert.Equal("partial", charge.Status);
    }

    [Fact]
    public void HighTemperatureAloneDoesNotProveSterilization()
    {
        var normal = Assert.Single(Analyze(F(0, "heating"), F(30) with { TemperatureC = 65 }, F(60), F(90, "heating")).Charges);
        Assert.Equal("normal", normal.Kind);
        var reported = Assert.Single(Analyze(F(0, "heating"), F(30) with { Sterilization = true }, F(60), F(90, "heating")).Charges);
        Assert.Equal("sterilization", reported.Kind);
    }

    [Fact]
    public void WindowClippingAndOpenEndAreExplicit()
    {
        var analysis = new DhwChargeAnalysis(45, 80);
        foreach (var row in new[] { F(0, "heating"), F(30), F(60), F(90) }) analysis.Observe(row);
        var charge = Assert.Single(analysis.Finish().Charges);
        Assert.Equal(45, charge.From); Assert.Equal(80, charge.To);
        Assert.True(charge.LeftClipped); Assert.True(charge.RightClipped);
        Assert.False(charge.StartObserved); Assert.False(charge.EndObserved);
        Assert.Null(charge.StartTemperatureC); Assert.Null(charge.EndTemperatureC);
        Assert.Equal("open", charge.Status);
    }

    [Theory]
    [InlineData(300, 1)]
    [InlineData(301, 2)]
    public void LongMissingDataDoesNotJoinSeparateCharges(int gap, int expected)
    {
        var analysis = new DhwChargeAnalysis(0, gap + 150);
        foreach (var row in new[] { F(0, "heating"), F(30), F(gap + 60), F(gap + 90), F(gap + 120, "heating") }) analysis.Observe(row);
        var result = analysis.Finish();
        Assert.Equal(expected, result.TotalCharges);
        Assert.All(result.Charges, charge => Assert.Equal("partial", charge.Status));
        Assert.All(result.Charges, charge => Assert.True(charge.Energy.ValidSeconds < charge.DurationSeconds || !charge.StartObserved || !charge.EndObserved));
    }

    [Fact]
    public void UnknownTailDoesNotCountAsKnownRuntimeOrCompleteEnergy()
    {
        var analysis = new DhwChargeAnalysis(0, 120);
        analysis.Observe(F(0, "heating")); analysis.Observe(F(30));
        var unknown = F(60, "unknown");
        analysis.Observe(unknown with { Energy = unknown.Energy with { Phase = "unknown", ExclusionReason = "unknown" } });
        var charge = Assert.Single(analysis.Finish().Charges);
        Assert.Equal(30, charge.KnownSeconds); Assert.True(charge.HasGap);
    }

    [Fact]
    public void LowEnergySuppressesRatioWithoutClaimingMissingMeasurements()
    {
        var a = F(30); a = a with { Energy = a.Energy with { ElectricalWatts = 1000 } };
        var b = F(60); b = b with { Energy = b.Energy with { ElectricalWatts = 1000 } };
        var charge = Assert.Single(Analyze(F(0, "heating"), a, b, F(90, "heating")).Charges);
        Assert.Equal("complete", charge.Status); Assert.Null(charge.Energy.PerformanceFactor);
        Assert.Equal("insufficientEnergy", charge.Energy.Status);
    }

    [Fact]
    public void LongTrailingOutageCannotMakeAChargeAppearOpenUntilWindowEnd()
    {
        var analysis = new DhwChargeAnalysis(0, 3600);
        analysis.Observe(F(0, "heating")); analysis.Observe(F(30));
        var charge = Assert.Single(analysis.Finish().Charges);
        Assert.Equal(60, charge.To); Assert.Equal(30, charge.KnownSeconds);
        Assert.Equal("partial", charge.Status); Assert.True(charge.HasGap);
        Assert.False(charge.EndObserved); Assert.False(charge.RightClipped);
    }

    [Fact]
    public void DhwOriginDefrostAtWindowStartIsShownAsPartialCharge()
    {
        var analysis = new DhwChargeAnalysis(60, 120);
        foreach (var t in new[] { 0, 30, 60, 90, 120 }) analysis.Observe(F(t, "defrost"));
        var charge = Assert.Single(analysis.Finish().Charges);
        Assert.True(charge.LeftClipped); Assert.True(charge.RightClipped);
        Assert.False(charge.StartObserved); Assert.Equal(60, charge.Energy.ValidSeconds);
    }

    [Fact]
    public void DerivedBoundaryAtWindowEndIsNotAnObservedEnd()
    {
        var boundary = F(90, "heating"); boundary = boundary with { Energy = boundary.Energy with { DerivedMode = true } };
        var charge = Assert.Single(Analyze(F(0, "heating"), F(30), F(60), boundary).Charges);
        Assert.False(charge.EndObserved); Assert.Null(charge.EndTemperatureC);
    }

    [Fact]
    public void DiaryRatioUsesEnergySumsInsteadOfAveragingChargeRatios()
    {
        var a = F(120); a = a with { Energy = a.Energy with { ElectricalWatts = 24000 } };
        var b = F(150); b = b with { Energy = b.Energy with { ElectricalWatts = 24000 } };
        var result = Analyze(F(0, "heating"), F(30), F(60), F(90, "heating"), a, b, F(180, "heating"));
        Assert.Equal(2, result.TotalCharges);
        Assert.Equal(0.8 / 0.6, result.PerformanceFactor!.Value, 10);
    }

    [Fact]
    public void DetailLimitDoesNotTruncateSummaryCountsOrEnergy()
    {
        var analysis = new DhwChargeAnalysis(0, 9090);
        for (var i = 0; i < 101; i++)
        {
            analysis.Observe(F(i * 90, "heating"));
            analysis.Observe(F(i * 90 + 30));
            analysis.Observe(F(i * 90 + 60, "heating"));
        }
        var result = analysis.Finish();
        Assert.Equal(101, result.TotalCharges); Assert.Equal(101, result.CompleteCharges);
        Assert.True(result.Truncated); Assert.Equal(100, result.Charges.Count);
        Assert.Equal(10.1, result.ElectricalKwh!.Value, 10);
        Assert.Equal(20.2, result.ThermalKwh!.Value, 10);
    }

    private static DiagnosticFrame F(long at, string phase = "hotWater") => new(
        new(at, at + 30, phase == "heating" ? "heat" : "dhw", 4, "alternative-mqtt", "1", 12000, 24000, at + 30, null)
            { Running = true, IsDefrost = phase == "defrost", AuxiliaryWatts = 0 }, phase, 40, false, false, true);

    private static DhwDiaryResult Analyze(params DiagnosticFrame[] rows)
    {
        var analysis = new DhwChargeAnalysis(0, rows.Last().Energy.Time);
        foreach (var row in rows) analysis.Observe(row);
        return analysis.Finish();
    }
}
