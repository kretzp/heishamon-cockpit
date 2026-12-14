using System.Security.Claims;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using OpenIddict.Abstractions;
using Xunit;

namespace Cockpit.Integration;

public sealed class McpSecurityTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private static ClaimsPrincipal Principal(string client = "a", string grant = "grant-a", string version = "1", params string[] scopes)
    {
        var identity = new ClaimsIdentity("test");
        identity.SetClaim("sub", "user").SetClaim("account_version", version);
        identity.SetPresenters(client); identity.SetAuthorizationId(grant); identity.SetScopes(scopes);
        return new(identity);
    }

    [Fact]
    public async Task PermissionMatrixUsesCurrentRoleScopesVersionAndBothPersistedSwitches()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mcp-permissions-" + Guid.NewGuid().ToString("N"));
        try
        {
            var users = new UserStore(Path.Combine(directory, "users.db"));
            users.CreateInitialAdmin("root", "Isolated-Root-Password-42");
            users.Create("user", "Isolated-User-Password-42", "reader");
            var settings = new AppSettingsStore(Path.Combine(directory, "settings.json"), 700);
            var handler = new McpPermissionHandler(users, settings);
            foreach (var role in new[] { "reader", "writer", "admin" })
            foreach (var enabled in new[] { false, true })
            foreach (var writes in new[] { false, true })
            foreach (var disabled in new[] { false, true })
            foreach (var scope in new[] { "cockpit.read", "cockpit.control", "cockpit.settings" })
            foreach (var hasScope in new[] { false, true })
            {
                var account = users.Find("user")!;
                users.Update("user", new(role, disabled, null, account.Version)); account = users.Find("user")!;
                settings.Save(settings.Read() with { McpEnabled = enabled, McpAllowWrites = writes }, false);
                var requirement = new McpPermission(scope, scope != "cockpit.read");
                var principal = Principal(version: account.Version.ToString(), scopes: hasScope ? [scope] : []);
                var context = new AuthorizationHandlerContext([requirement], principal, null);
                await handler.HandleAsync(context);
                var expected = enabled && !disabled && hasScope && (scope == "cockpit.read" || writes && (scope == "cockpit.settings" ? role == "admin" : role is "writer" or "admin"));
                Assert.Equal(expected, context.HasSucceeded);
                if (expected)
                {
                    var stale = new AuthorizationHandlerContext([requirement], Principal(version: "0", scopes: [scope]), null);
                    await handler.HandleAsync(stale); Assert.False(stale.HasSucceeded);
                }
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void BrowserApprovalRequiresAnActiveMatchingAccountAndUnexpiredChallenge()
    {
        var clock = new Clock();
        var drafts = new McpDrafts(clock, browserApproval: true);
        var account = new UserAccount("user", "admin", false, 1);
        var id = Guid.NewGuid();
        drafts.Add(Principal(), "settings", id, "fixture");
        var preview = drafts.Review(account, "settings", id);
        Assert.Equal("a", preview.Client);
        Assert.Throws<CommandRejected>(() => drafts.Review(account with { Username = "other" }, "settings", id));
        Assert.Throws<CommandRejected>(() => drafts.Review(account with { Role = "writer" }, "settings", id));
        Assert.Throws<CommandRejected>(() => drafts.Review(account with { Disabled = true }, "settings", id));
        Assert.Throws<CommandRejected>(() => drafts.Review(account with { Version = 2 }, "settings", id));
        Assert.Throws<CommandRejected>(() => drafts.Review(account, "settings", id, Guid.NewGuid()));
        Assert.Throws<CommandRejected>(() => drafts.Take(Principal(), "settings", id));
        clock.Now += TimeSpan.FromSeconds(60);
        Assert.Throws<CommandRejected>(() => drafts.Review(account, "settings", id, preview.Challenge));
        Assert.Throws<CommandRejected>(() => drafts.Take(Principal(), "settings", id));
    }

    [Fact]
    public void DraftsAreBoundToClientGrantAndVersionExpireAndConsumeOnce()
    {
        var clock = new Clock(); var drafts = new McpDrafts(clock); var user = Principal(); var id = Guid.NewGuid();
        drafts.Add(user, "scalar", id, "draft");
        Assert.Throws<CommandRejected>(() => drafts.Take(Principal(client: "b"), "scalar", id));
        Assert.Throws<CommandRejected>(() => drafts.Take(Principal(grant: "grant-b"), "scalar", id));
        Assert.Throws<CommandRejected>(() => drafts.Take(Principal(version: "2"), "scalar", id));
        Assert.Throws<CommandRejected>(() => drafts.Add(Principal(client: "b"), "scalar", id, "stolen"));
        Assert.Equal("draft", drafts.Take(user, "scalar", id));
        Assert.Throws<CommandRejected>(() => drafts.Take(user, "scalar", id));
        drafts.Add(user, "settings", id, "draft"); clock.Now += TimeSpan.FromSeconds(59);
        drafts.Add(user, "settings", id, "draft"); clock.Now += TimeSpan.FromSeconds(1);
        Assert.Throws<CommandRejected>(() => drafts.Take(user, "settings", id));
        drafts.Clear();
        for (var index = 0; index < 16; index++) drafts.Add(user, "scalar", Guid.NewGuid(), "draft");
        var prepared = false;
        Assert.Throws<CommandRejected>(() => drafts.Prepare(user, "scalar", () => { prepared = true; return Guid.NewGuid(); }, value => value));
        Assert.False(prepared);
    }

    [Fact]
    public async Task DisablingWaitsForAcceptedWriteThenBlocksSubsequentWork()
    {
        var gate = new McpOperationGate(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var disabled = false;
        var write = gate.RunAsync(async () => { entered.SetResult(); await release.Task; Assert.False(disabled); return true; });
        await entered.Task;
        var disable = gate.RunAsync(() => { disabled = true; return Task.FromResult(true); });
        Assert.False(disable.IsCompleted); release.SetResult(); await write; await disable;
        Assert.True(disabled);
    }
}
