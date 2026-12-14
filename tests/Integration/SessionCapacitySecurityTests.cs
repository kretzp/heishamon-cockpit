using Cockpit.Domain;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class RememberedSessionTests
{
    [Fact]
    public void LegacySessionsKeepTheirOriginalAbsoluteAndIdleDeadlines()
    {
        var clock = new Clock();
        var users = CreateUsers();
        var auth = new SimulatorUsers(users, clock);
        var session = auth.CreateSession(users.Find("administrator")!, true);
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DatabasePath}"))
        {
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = "ALTER TABLE RememberedSessions DROP COLUMN LastSeenUtc";
            sql.ExecuteNonQuery();
        }
        clock.Now = clock.Now.AddDays(6);
        Assert.True(new SimulatorUsers(new UserStore(DatabasePath), clock).Valid(session.Id));
        clock.Now = clock.Now.AddDays(7);
        Assert.False(new SimulatorUsers(new UserStore(DatabasePath), clock).Valid(session.Id));
    }

    [Fact]
    public void SevenIdleDaysInvalidatePersistentSessionsAcrossRestarts()
    {
        var clock = new Clock();
        var users = CreateUsers();
        var session = new SimulatorUsers(users, clock).CreateSession(users.Find("administrator")!, true);
        clock.Now = clock.Now.AddDays(7);
        Assert.False(new SimulatorUsers(new UserStore(DatabasePath), clock).Valid(session.Id));
        Assert.Throws<CommandRejected>(() => users.Create("weak", "Passwort123!", "reader"));
    }

    [Fact]
    public void FailedLoginBudgetIsBoundToOneAccount()
    {
        var users = CreateUsers();
        var auth = new SimulatorUsers(users);
        for (var i = 0; i < 5; i++) Assert.Null(auth.Verify(new("fixture", "incorrect-credential")));
        Assert.Equal(429, Assert.Throws<CommandRejected>(() => auth.Verify(new("fixture", "incorrect-credential"))).Status);
        Assert.NotNull(auth.Verify(new("administrator", Password)));
        Assert.Throws<CommandRejected>(() => users.Create("weak", "password1234", "reader"));
    }

    [Fact]
    public void PasswordAloneDoesNotResetTheCertificateFailureBudget()
    {
        var auth = new SimulatorUsers(CreateUsers());
        for (var i = 0; i < 5; i++)
            Assert.Null(auth.Verify(new("administrator", Password), certificateAccepted: false));
        Assert.Equal(429, Assert.Throws<CommandRejected>(() => auth.Verify(new("administrator", Password))).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReaderCannotExhaustAdministratorSessions(bool remember)
    {
        var users = CreateUsers(); users.Create("reader", Password, "reader");
        var auth = new SimulatorUsers(users);
        var reader = users.Find("reader")!;
        var existing = Enumerable.Range(0, SimulatorUsers.SessionsPerAccount).Select(_ => auth.CreateSession(reader, remember)).ToArray();
        var error = Assert.Throws<CommandRejected>(() => auth.CreateSession(reader, remember));
        Assert.Equal(429, error.Status); Assert.Equal("session_limit", error.Code);
        var admin = auth.CreateSession(users.Find("administrator")!, remember);
        Assert.True(auth.Valid(admin.Id));
        Assert.All(existing, s => Assert.True(auth.Valid(s.Id)));
        if (remember) Assert.True(new SimulatorUsers(new UserStore(DatabasePath)).Valid(admin.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentLoginsCannotExceedOneAccountsCapacity(bool remember)
    {
        var users = CreateUsers(); var account = users.Find("administrator")!;
        var auth = new SimulatorUsers(users);
        // Distinct stores exercise the persisted transaction, not just one lock.
        var other = remember ? new SimulatorUsers(new UserStore(DatabasePath)) : auth;
        for (var i = 0; i < 95; i++) auth.CreateSession(account, remember);
        var accepted = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => {
            try { (i % 2 == 0 ? auth : other).CreateSession(account, remember); return true; }
            catch (CommandRejected e) when (e.Code == "session_limit") { return false; }
        })));
        Assert.Equal(5, accepted.Count(x => x));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExpiryAndAccountVersionChangesFreeOnlyThatAccountsCapacity(bool remember)
    {
        var clock = new Clock(); var users = CreateUsers(); var auth = new SimulatorUsers(users, clock);
        var account = users.Find("administrator")!;
        for (var i = 0; i < 100; i++) auth.CreateSession(account, remember);
        users.Update(account.Username, new(account.Role, false, null, account.Version));
        account = users.Find(account.Username)!;
        var updated = auth.CreateSession(account, remember);
        Assert.True(auth.Valid(updated.Id));
        for (var i = 0; i < 99; i++) auth.CreateSession(account, remember);
        clock.Now = updated.Expires;
        Assert.True(auth.Valid(auth.CreateSession(account, remember).Id));
        Assert.False(auth.Valid(updated.Id));
    }
}
