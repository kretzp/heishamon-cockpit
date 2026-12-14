using Cockpit.Application;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;
namespace Cockpit.Integration;
public sealed class CommandJournalTests
{
    private sealed class NoTransport : ISimulatorCommands
    {
        public void SetValue(string key, double value) => throw new InvalidOperationException();
    }

    [Fact]
    public void WorkingSetPreservesOpenOperationsRecentSendsAndHistoricalReplayKeys()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "commands.db");
            var now = DateTimeOffset.UtcNow;
            var old = new CommandRecord(Guid.NewGuid(), Guid.NewGuid(), "fixture", "setDhwHeatDelta", -5, -6,
                null, "revision", CommandState.Cancelled, now.AddDays(-3), now, null, "test");
            var pending = old with { Id = Guid.NewGuid(), IdempotencyKey = Guid.NewGuid(), State = CommandState.Validated };
            var recent = old with { Id = Guid.NewGuid(), IdempotencyKey = Guid.NewGuid(), SentUtc = now.AddSeconds(-10) };
            using (var journal = new SqliteCommandJournal(path))
            {
                journal.Save(old); journal.Save(pending); journal.Save(recent);
                for (var i = 0; i < 140; i++)
                    journal.Save(old with { Id = Guid.NewGuid(), IdempotencyKey = Guid.NewGuid(), CreatedUtc = now.AddMinutes(-i) });
            }
            using var reopened = new SqliteCommandJournal(path);
            var active = reopened.ReadWorkingSet(now);
            Assert.Equal(130, active.Count);
            Assert.Contains(pending, active);
            Assert.Contains(recent, active);
            Assert.DoesNotContain(old, active);
            Assert.Equal(old, reopened.Find(old.Id));
            Assert.Equal(old, reopened.Find(old.User, old.IdempotencyKey));
            Assert.Null(reopened.Find("someone-else", old.IdempotencyKey));
            var service = new CommandService(new TelemetryStore(SourceKind.Simulator), reopened, new NoTransport());
            Assert.Equal(old, service.Cancel(old.User, old.Id));
            Assert.Equal(old, service.Confirm(old.User, old.Id));
        }
        finally { dir.Delete(true); }
    }

    [Fact] public void RestartReadsLatestAndKeepsEveryTransition()
    {
        var folder=Path.Combine(Path.GetTempPath(),"cockpit-command-"+Guid.NewGuid()); Directory.CreateDirectory(folder); var path=Path.Combine(folder,"audit.db");
        try {
            var now=DateTimeOffset.UtcNow; var c=new CommandRecord(Guid.NewGuid(),Guid.NewGuid(),"test","setDhwHeatDelta",-5,-6,null,"revision",CommandState.Draft,now,now,null,"draft");
            using(var journal=new SqliteCommandJournal(path)) { journal.Save(c); journal.Save(c with { State=CommandState.Validated }); Assert.Throws<IOException>(()=>new SqliteCommandJournal(path)); }
            using(var journal=new SqliteCommandJournal(path)) Assert.Equal(CommandState.Validated,Assert.Single(journal.Read()).State);
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path, Pooling=false }.ToString()); db.Open(); using var cmd=db.CreateCommand(); cmd.CommandText="SELECT COUNT(*) FROM CommandAudit"; Assert.Equal(2L,cmd.ExecuteScalar());
        } finally { Directory.Delete(folder,true); }
    }
}
