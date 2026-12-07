using Cockpit.Application;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class DiagnosticEfficiencyTests
{
    [Fact]
    public async Task OutdoorProfileMatchesExistingHeatingEnergyAndPreservesSourceBoundary()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var start = DateTimeOffset.Parse("2026-01-01T00:00:00+01:00");
        await Seed(2881, (i, v) => { Alternative(v, generation: i < 1440 ? 1 : 2, heater: 100); v["outsideTemperature"] = 1; }, start);
        var period = await store.DiagnosticEfficiencyAsync(start, start.AddDays(1), new(0), default);
        var profile = await store.OutdoorEfficiencyAsync(new(2026,1,1), new(2026,1,2), default);
        Assert.Equal(2, profile.Sources.Count); Assert.Equal(2, profile.Bins.Count);
        Assert.Equal(86400, profile.TemperatureSeconds); Assert.Equal(86400, profile.Classed.Seconds);
        Assert.Equal(period.Modes[0].ElectricalKwh!.Value, profile.Bins.Sum(b => b.Energy.ElectricalKwh!.Value), 8);
        Assert.Equal(period.Modes[0].ThermalKwh!.Value, profile.Bins.Sum(b => b.Energy.ThermalKwh!.Value), 8);
        Assert.Null(profile.Classed.PerformanceFactor); // no combined cross-source AZ
        Assert.All(profile.Bins, b => Assert.True(b.SmallSample));
    }

    [Theory]
    [InlineData("2026-03-29", 23)] [InlineData("2026-10-25", 25)]
    public async Task OutdoorCalendarUsesActualDstDayLength(string date, int hours)
    {
        using var store = Open(); await store.InitializeAsync(default);
        var from=DateOnly.Parse(date); var r=await store.OutdoorEfficiencyAsync(from,from.AddDays(1),default);
        Assert.Equal(hours*3600, r.ExpectedSeconds); Assert.Equal(hours*3600, r.UnknownStateSeconds);
        Assert.Null(r.Classed.ElectricalKwh); Assert.Empty(r.Bins);
    }

    [Fact]
    public async Task OutdoorRangeIsBoundedToCompletedLocalDaysAndHonorsCancellation()
    {
        using var store = Open(); await store.InitializeAsync(default);
        await Assert.ThrowsAsync<HistoryRequestException>(() => store.OutdoorEfficiencyAsync(new(2026,1,1),new(2026,2,1),default));
        await Assert.ThrowsAsync<HistoryRequestException>(() => store.OutdoorEfficiencyAsync(new(2026,1,2),new(2026,1,1),default));
        await Assert.ThrowsAsync<HistoryRequestException>(() => store.OutdoorEfficiencyAsync(new(1969,1,1),new(1969,1,2),default));
        await Assert.ThrowsAsync<HistoryRequestException>(() => store.OutdoorEfficiencyAsync(new(2099,1,1),new(2099,1,2),default));
        using var c=new CancellationTokenSource(); c.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.OutdoorEfficiencyAsync(new(2026,1,1),new(2026,1,2),c.Token));
    }

    [Fact]
    public async Task OutdoorUnknownHeaterEnergyIsPartialAndDoesNotProduceAClassAz()
    {
        using var store = Open(); await store.InitializeAsync(default);
        var start=DateTimeOffset.Parse("2026-01-01T00:00:00+01:00");
        await Seed(2881, (_,v) => { v["outsideTemperature"]=1; v["internalHeaterState"]=1; },start);
        var r=await store.OutdoorEfficiencyAsync(new(2026,1,1),new(2026,1,2),default);
        Assert.Empty(r.Bins); Assert.Equal(86400,r.Incomplete.Seconds);
        Assert.Equal(24,r.Incomplete.ElectricalKwh!.Value,8); Assert.Null(r.Incomplete.AuxiliaryKwh);
        Assert.Null(r.Incomplete.PerformanceFactor); Assert.Null(r.Classed.ElectricalKwh);
        Assert.Equal(0,r.UnknownStateSeconds);
    }
    [Fact]
    public async Task OutdoorOutageMatchesCyclesWithUnknownRecordsAndShortPhysicalGap()
    {
        using var store=Open();await store.InitializeAsync(default);
        var start=DateTimeOffset.Parse("2026-01-01T00:00:00+01:00");
        await Seed(2881,(i,v)=>{v["outsideTemperature"]=1;if(i is >=4 and <24)v.Remove("compressorFrequency");},start);
        var first=start.ToUnixTimeSeconds();
        await Sql($"DELETE FROM Samples WHERE Time>={first+300} AND Time<{first+420}");
        var cycles=await store.CyclesAsync(start,start.AddDays(1),default);
        var r=await store.OutdoorEfficiencyAsync(new(2026,1,1),new(2026,1,2),default);
        Assert.Equal(600,cycles.SystemOutageSeconds);Assert.Equal(cycles.SystemOutageSeconds,r.SystemOutageSeconds);
    }

}
