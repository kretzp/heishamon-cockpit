using Cockpit.Domain;
using Xunit;

namespace Cockpit.Unit;

public sealed class DiagnosticDayStateTests
{
    private static DiagnosticPeriodState Empty(long from, long to) => new(from, to,
        new Dictionary<string, long> { ["heat"]=0, ["dhw"]=0, ["cooling"]=0 },
        new Dictionary<string, long> { ["dataGap"]=to-from }, []);
    [Fact]
    public void PeriodMergeRejectsSkippedAndRepeatedDaysAndCannotFinishAPartialMerge()
    {
        var a = new PeriodEfficiencyAnalysis(0, 172800);
        Assert.Throws<InvalidOperationException>(() => a.MergeState(Empty(86400,172800)));
        a.MergeState(Empty(0,86400));
        Assert.Throws<InvalidOperationException>(() => a.MergeState(Empty(0,86400)));
        Assert.Throws<InvalidOperationException>(() => a.Finish());
        a.MergeState(Empty(86400,172800));
        Assert.Equal(172800,a.Finish().Exclusions.Single().Seconds);
    }
    [Fact]
    public void OutdoorCannotFinishWithoutEveryRequestedDay()
    {
        var first = new OutdoorDayWindow("one",0,86400); var next = new OutdoorDayWindow("two",86400,172800);
        var result = new OutdoorEfficiencyAnalysis([first,next]);
        result.MergeDay(new OutdoorEfficiencyAnalysis([first]).ExportDay());
        Assert.Throws<InvalidOperationException>(() => result.Finish());
        result.MergeDay(new OutdoorEfficiencyAnalysis([next]).ExportDay());
        Assert.Equal(172800,result.Finish().SystemOutageSeconds);
    }
}
