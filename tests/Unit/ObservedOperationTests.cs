using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class ObservedOperationTests
{
    private static DiagnosticFrame F(long t, bool? running = true, bool? defrost = false, long step = 30) =>
        new(new(t, t + step, "heat", 4, "external", "1", 800, 3000, t + step, null),
            "heating", null, null, false, running) { ReportedDefrost = defrost };

    [Fact]
    public void OpenRunNeedsNoObservedStartAndCountsOnlySelectedSeconds()
    {
        var a = new ObservedOperationAnalysis(300, 900);
        for (var t = 0; t <= 1200; t += 30) a.Observe(F(t));
        var r = a.Finish();
        Assert.Equal(600, r.LongestRunningSeconds); Assert.True(r.SustainedOperation);
        Assert.Equal(0, r.RegularStops);
    }

    [Fact]
    public void RecordedDefrostInterruptionsPauseButDoNotAddRunningTime()
    {
        var a = new ObservedOperationAnalysis(0, 900);
        for (var t = 0; t <= 900; t += 30) a.Observe(F(t, t is < 300 or >= 600 ? true : false, t >= 300 && t < 600));
        var r = a.Finish();
        Assert.Equal(600, r.LongestRunningSeconds); Assert.True(r.SustainedOperation);
        Assert.Equal(0, r.RegularStops);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void OffAndDefrostAloneNeverProveSustainedOperation(bool running, bool defrost)
    {
        var a = new ObservedOperationAnalysis(0, 1800);
        for (var t = 0; t <= 1800; t += 30) a.Observe(F(t, running, defrost));
        Assert.False(a.Finish().SustainedOperation); Assert.Equal(0, a.Finish().LongestRunningSeconds);
    }

    [Theory]
    [InlineData("physical")]
    [InlineData("compressor")]
    [InlineData("defrost")]
    public void MissingDataCannotJoinShortBlocksIntoLongEvidence(string kind)
    {
        var a = new ObservedOperationAnalysis(0, 630);
        for (var t = 0; t <= 630; t += 30)
        {
            if (t == 300 && kind == "physical") continue;
            a.Observe(F(t, t == 300 && kind == "compressor" ? null : true,
                t == 300 && kind == "defrost" ? null : false));
        }
        var r = a.Finish();
        Assert.Equal(300, r.LongestRunningSeconds); Assert.Equal(30, r.UnknownSeconds);
        Assert.False(r.SustainedOperation);
    }

    [Fact]
    public void RegularStopIsNotExemptedByAnInferredDefrostPhase()
    {
        var a = new ObservedOperationAnalysis(0, 660);
        for (var t = 0; t <= 660; t += 30) a.Observe(t == 600
            ? F(t, false) with { Phase = "defrost" } : F(t));
        Assert.Equal(1, a.Finish().RegularStops);
        Assert.True(a.Finish().SustainedOperation);
        Assert.Equal(600, a.Finish().LongestRunningSeconds);
    }

    [Fact]
    public void FiveMinutesAndLookaheadDoNotProveTenMinutes()
    {
        var a = new ObservedOperationAnalysis(0, 300);
        for (var t = 0; t <= 1200; t += 30) a.Observe(F(t));
        Assert.Equal(300, a.Finish().LongestRunningSeconds); Assert.False(a.Finish().SustainedOperation);
    }
    [Fact]
    public void RegularStopsKeepLongEvidenceButNeverJoinShortRuns()
    {
        var a = new ObservedOperationAnalysis(0, 660);
        for (var t = 0; t <= 660; t += 30) a.Observe(F(t, t != 300));
        Assert.Equal(330, a.Finish().LongestRunningSeconds);
        Assert.Equal(1, a.Finish().RegularStops); Assert.False(a.Finish().SustainedOperation);
    }

}
