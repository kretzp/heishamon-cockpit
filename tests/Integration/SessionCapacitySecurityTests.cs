using Cockpit.Domain;
using Xunit;

namespace Cockpit.Integration;

public sealed partial class RememberedSessionTests
{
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
