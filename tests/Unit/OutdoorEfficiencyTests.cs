using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class OutdoorEfficiencyTests
{
    private static DiagnosticFrame F(long t, double? outside = 1, double electric = 1000, double? heat = 3000, double? aux = 100,
        string generation = "1", long step = 300) => new(new(t, t + step, "heat", 4, "alternative-mqtt", generation,
            electric, heat, t + step, heat is null ? "invalidPower" : null) { AuxiliaryWatts = aux },
        "heating", null, false, false, true) { OutsideTemperatureC = outside, ReportedDefrost = false, AuxiliaryMeasured = true };
    private static OutdoorEfficiencyAnalysis A(int days = 1) => new(Enumerable.Range(0, days)
        .Select(i => new OutdoorDayWindow("day" + i, i * 86400L, (i + 1) * 86400L)).ToArray());
    private static void Fill(OutdoorEfficiencyAnalysis a, Func<long, DiagnosticFrame> row, long to = 86400, long step = 300)
    { for (long t = 0; t <= to; t += step) a.Observe(row(t)); }

    [Theory]
    [InlineData(-.5, -2)] [InlineData(0, 0)] [InlineData(1.999, 0)] [InlineData(2, 2)]
    public void FixedClassBoundaries(double value, double lower) => Assert.Equal(lower, OutdoorEfficiencyAnalysis.ClassLower(value));

    [Fact]
    public void UsesDailyMeanAndRatioOfSumsRatherThanPointTemperatureOrDailyRatios()
    {
        var a = A(2);
        Fill(a, t => F(t, outside: t % 86400 < 43200 ? -1 : 3,
            electric: t < 86400 ? 10000d / 24 : 30000d / 24,
            heat: t < 86400 ? 30000d / 24 : 60000d / 24, aux: 0), 172800);
        var bin = Assert.Single(a.Finish().Bins);
        Assert.Equal(0, bin.LowerC); Assert.Equal(2, bin.HeatingDays); Assert.True(bin.SmallSample);
        Assert.Equal(90, bin.Energy.ThermalKwh!.Value, 8); Assert.Equal(40, bin.Energy.ElectricalKwh!.Value, 8);
        Assert.Equal(2.25, bin.Energy.PerformanceFactor!.Value, 8);
    }

    [Theory]
    [InlineData(71970, false)] [InlineData(72000, true)]
    public void WeatherNeedsActualTwentyHours(long seconds, bool qualified)
    {
        var a = A(); Fill(a, t => F(t, outside: t < seconds ? 1 : null, step: 30), step: 30);
        Assert.Equal(seconds, a.Finish().Days[0].TemperatureSeconds);
        Assert.Equal(qualified, a.Finish().Days[0].QualifiedWeather);
        Assert.Equal(qualified ? 1 : 0, a.Finish().Bins.Count);
        var row = Assert.Single(a.Finish().Days[0].Sources);
        Assert.True(row.Unclassified.Seconds > 0);
        Assert.Equal(72, (row.Classed.ThermalKwh ?? 0) + row.Unclassified.ThermalKwh!.Value, 8);
    }

    [Fact]
    public void SparseSamplesAndPhysicalOutageNeverSupplyWeatherOrEnergy()
    {
        var a = A(); Fill(a, t => F(t), step: 3600);
        Assert.Empty(a.Finish().Bins); Assert.Equal(7200, a.Finish().TemperatureSeconds);
        Assert.True(a.Finish().SystemOutageSeconds > 0);
        Assert.All(a.Finish().Days[0].Sources, s => Assert.Null(s.Classed.PerformanceFactor));
    }

    [Fact]
    public void UnknownAuxiliaryHasOnlyPartialComponentsAndNoRatio()
    {
        var a = A(); Fill(a, t => F(t, aux: t == 300 ? null : 100));
        var d = Assert.Single(a.Finish().Days[0].Sources);
        Assert.Equal(300, d.Incomplete.Seconds); Assert.Null(d.Incomplete.AuxiliaryKwh);
        Assert.Null(d.Incomplete.PerformanceFactor); Assert.False(d.Incomplete.Complete);
        Assert.Equal(86400 - 300, d.Classed.Seconds);
        Assert.Equal(3000d / 1100, Assert.Single(a.Finish().Bins).Energy.PerformanceFactor!.Value, 8);
    }

    [Fact]
    public void MissingThermalPairKeepsKnownElectricityWithoutZeroFilledHeat()
    {
        var a = A(); Fill(a, t => F(t, heat: t == 300 ? null : 3000));
        var partial = Assert.Single(a.Finish().Days[0].Sources).Incomplete;
        Assert.Equal(600, partial.Seconds); Assert.Null(partial.ThermalKwh);
        Assert.True(partial.ElectricalKwh > 0); Assert.Null(partial.PerformanceFactor);
    }

    [Fact]
    public void SourceChangeAtRightEndpointKeepsLeftIntervalAndSeparateSources()
    {
        var a = A(); Fill(a, t => F(t, generation: t < 43200 ? "1" : "2"));
        var r = a.Finish(); Assert.Equal(2, r.Sources.Count); Assert.Equal(2, r.Bins.Count);
        Assert.Equal(86400, r.Bins.Sum(b => b.Energy.Seconds));
        Assert.Equal(72, r.Bins.Sum(b => b.Energy.ThermalKwh!.Value), 8);
        Assert.Equal(26.4, r.Bins.Sum(b => b.Energy.ElectricalKwh!.Value), 8);
    }

    [Fact]
    public void ZeroHeatDaysKeepElectricityInClassDenominator()
    {
        var a = A(2); Fill(a, t => F(t, heat: t < 86400 ? 3000 : 0, aux: 0), 172800);
        var b = Assert.Single(a.Finish().Bins); Assert.Equal(2, b.HeatingDays);
        Assert.Equal(48, b.Energy.ElectricalKwh!.Value, 8); Assert.Equal(1.5, b.Energy.PerformanceFactor!.Value, 8);
    }

    [Fact]
    public void DefrostAndAuxiliaryAreSubtotalsAndDhwDoesNotEnterHeating()
    {
        var a = A(); Fill(a, t => t < 300 ? F(t) with { Phase = "defrost", Energy = F(t).Energy with { IsDefrost = true } }
            : t < 600 ? F(t) with { Phase = "hotWater", Energy = F(t).Energy with { Phase = "dhw" } } : F(t));
        var b = Assert.Single(a.Finish().Bins); Assert.Equal(86100, b.Energy.Seconds);
        Assert.Equal(1100d * 300 / 3600000, b.Energy.DefrostKwh!.Value, 8);
        Assert.Equal(1100d * 86100 / 3600000, b.Energy.ElectricalKwh!.Value, 8);
    }

    [Fact]
    public void StandbyIsSeparateAndDoesNotProduceHeatingClassWithoutDelivery()
    {
        var a = A(); Fill(a, t => F(t, heat: 0, aux: 0) with { Energy = F(t, heat: 0, aux: 0).Energy with { Running = false } });
        Assert.Empty(a.Finish().Bins); Assert.Equal(24, a.Finish().StandbyKwh!.Value, 8);
    }

    [Theory]
    [InlineData(.499, false)] [InlineData(.5, true)]
    public void EnergyMinimumAppliesToClassAndNotDayCount(double kwh, bool ratio)
    {
        var a = A(); Fill(a, t => F(t, electric: kwh * 1000 / 24, aux: 0));
        Assert.Equal(ratio, Assert.Single(a.Finish().Bins).Energy.PerformanceFactor.HasValue);
    }

    [Fact]
    public void EntirelyEmptyHistoryIsExplicitlyUnknown()
    {
        var r = A().Finish(); Assert.Empty(r.Bins); Assert.Empty(r.Sources);
        Assert.Equal(86400, r.UnknownStateSeconds); Assert.Null(r.StandbyKwh);
    }
    [Fact]
    public void ShortPhysicalGapInsideNormalizedOutageBelongsToTheWholeOutage()
    {
        var a = new OutdoorEfficiencyAnalysis([new("day",0,900)]);
        for (long t=0;t<=900;t+=30) {
            if (t is >=300 and <420) continue;
            var f=F(t,step:30);
            a.Observe(t is >=120 and <720 ? f with { Phase="outage", CompressorRunning=null,
                Energy=f.Energy with { Phase="unknown", ExclusionReason="unknown" } } : f);
        }
        var r=a.Finish(); Assert.Equal(600,r.SystemOutageSeconds); Assert.Equal(600,r.UnknownStateSeconds);
    }

    [Fact]
    public void UnnormalizedUnknownTailStillCountsWholeLongOutageButMissingDefrostAloneDoesNot()
    {
        var a=new OutdoorEfficiencyAnalysis([new("day",0,900)]);
        var b=new OutdoorEfficiencyAnalysis([new("day",0,900)]);
        for(long t=0;t<=900;t+=30) {
            var f=F(t,step:30);
            a.Observe(t is >=120 and <480 ? f with {Phase="gap",CompressorRunning=null,Energy=f.Energy with{Phase="unknown",ExclusionReason="unknown"}}:f);
            b.Observe(t is >=120 and <480 ? f with {ReportedDefrost=null}:f);
        }
        Assert.Equal(360,a.Finish().SystemOutageSeconds);Assert.Equal(360,a.Finish().UnknownStateSeconds);
        Assert.Equal(0,b.Finish().SystemOutageSeconds);Assert.Equal(360,b.Finish().UnknownStateSeconds);
    }

    [Fact]
    public void DefrostCompressorPauseKeepsPrimaryStandbyOutsideChargedDefrostSubtotal()
    {
        var a=A();Fill(a,t=>F(t,heat:0) with {Phase="defrost",ReportedDefrost=true,
            Energy=F(t,heat:0).Energy with {IsDefrost=true,Running=false}});
        var e=Assert.Single(a.Finish().Bins).Energy;
        Assert.Equal(2.4,e.ElectricalKwh!.Value,8);Assert.Equal(2.4,e.DefrostKwh!.Value,8);
        Assert.Equal(24,a.Finish().StandbyKwh!.Value,8);Assert.Null(e.PerformanceFactor);
    }

    [Fact]
    public void AllSourcesAreProcessedAcrossTheWholeProfile()
    {
        var a=A(2);Fill(a,t=>F(t,generation:(t/900).ToString()),172800);
        var r=a.Finish();Assert.Equal(192,r.Sources.Count);Assert.NotEmpty(r.Days[1].Sources);
        Assert.Equal(172800, r.Classed.Seconds);
        Assert.Equal(172800, r.Bins.Sum(b => b.Energy.Seconds));
        Assert.Equal(0,r.Days.Sum(d=>d.Exclusions.Where(e=>e.Reason=="sourceLimit").Sum(e=>e.Seconds)));
        Assert.Null(r.Classed.PerformanceFactor);
    }

    [Theory]
    [InlineData(23)] [InlineData(25)]
    public void WeatherDurationAndEnergyUseActualDayLength(int hours)
    {
        var a=new OutdoorEfficiencyAnalysis([new("day",0,hours*3600)]);
        Fill(a,t=>F(t),hours*3600);
        Assert.Equal(hours*3600,a.Finish().TemperatureSeconds);
        Assert.Equal(hours*3,Assert.Single(a.Finish().Bins).Energy.ThermalKwh!.Value,8);
    }

    [Fact]
    public void EntirelyUnknownEnergyComponentsRemainNull()
    {
        var a=A();Fill(a,t=>F(t) with {Energy=F(t).Energy with {ElectricalWatts=null,ThermalWatts=null,AuxiliaryWatts=null,ExclusionReason="invalidPower"}});
        var e=a.Finish().Incomplete;Assert.Equal(86400,e.Seconds);
        Assert.Null(e.ElectricalKwh);Assert.Null(e.ThermalKwh);Assert.Null(e.AuxiliaryKwh);Assert.Null(e.PerformanceFactor);
    }

}
