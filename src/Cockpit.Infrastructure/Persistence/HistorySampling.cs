using Cockpit.Application;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    private void ValidateQuery(HistoryQuery query, SamplingTimeline schedule, bool export = false)
    {
        var grid = schedule.GridSeconds(query.From.ToUnixTimeSeconds(), CeilingSeconds(query.To));
        query.Validate(Policy with { SampleSeconds = grid }, export);
    }
}
