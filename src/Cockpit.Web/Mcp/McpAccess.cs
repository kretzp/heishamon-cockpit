using System.Security.Claims;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;
using System.Threading.RateLimiting;

public sealed class CockpitWriteLimiter : IDisposable
{
    private readonly FixedWindowRateLimiter budget = new(new FixedWindowRateLimiterOptions {
        PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    public RateLimiter Limiter { get; }
    public CockpitWriteLimiter() => Limiter = new SharedBudget(budget);
    public void Dispose() => budget.Dispose();

    // HTTP partitions may evict/dispose their limiter. DI alone owns this budget,
    // which must remain shared with MCP and must never reset on partition eviction.
    private sealed class SharedBudget(FixedWindowRateLimiter budget) : RateLimiter
    {
        public override TimeSpan? IdleDuration => null;
        public override RateLimiterStatistics? GetStatistics() => budget.GetStatistics();
        protected override RateLimitLease AttemptAcquireCore(int permitCount) => budget.AttemptAcquire(permitCount);
        protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken)
            => budget.AcquireAsync(permitCount, cancellationToken);
    }
}

public sealed class McpOperationGate
{
    private readonly SemaphoreSlim gate = new(1, 1);
    public async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try { return await action(); } finally { gate.Release(); }
    }
}

public sealed class McpPermission(string scope, bool write = false) : IAuthorizationRequirement
{
    public string Scope { get; } = scope;
    public bool Write { get; } = write;
}

public sealed class McpPermissionHandler(UserStore users, AppSettingsStore settings) : AuthorizationHandler<McpPermission>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, McpPermission requirement)
    {
        var user = context.User;
        var account = users.Find(user.GetClaim(Claims.Subject) ?? "");
        var current = settings.Read();
        if (current.McpEnabled && user.Identity?.IsAuthenticated == true && account is { Disabled: false }
            && user.GetClaim("account_version") == account.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)
            && user.HasScope(requirement.Scope)
            && (!requirement.Write || current.McpAllowWrites && account.Role is "writer" or "admin")
            && (requirement.Scope != "cockpit.settings" || account.Role == "admin")) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public sealed class McpDrafts(TimeProvider? clock = null)
{
    private readonly object gate = new();
    private readonly Dictionary<(string, Guid), Entry> entries = new();
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private sealed record Entry(string Owner, DateTimeOffset Expires, object Value);
    private static string Owner(ClaimsPrincipal user) => string.Join('|', user.GetClaim(Claims.Subject),
        user.GetClaim("account_version"), user.GetClaim(Claims.Private.Presenter), user.GetAuthorizationId());

    public void Add(ClaimsPrincipal user, string area, Guid id, object value)
    {
        lock (gate)
        {
            foreach (var key in entries.Where(p => p.Value.Expires <= time.GetUtcNow()).Select(p => p.Key).ToArray()) entries.Remove(key);
            if (entries.Count >= 1600 || entries.Values.Count(e => e.Owner == Owner(user)) >= 16)
                throw new CommandRejected(429, "mcp_draft_limit");
            if (entries.TryGetValue((area, id), out var existing))
            {
                if (existing.Owner != Owner(user)) throw new CommandRejected(403, "mcp_draft_owner");
                return; // Idempotent preparation must not extend the confirmation window.
            }
            entries.Add((area, id), new(Owner(user), time.GetUtcNow().AddSeconds(60), value));
        }
    }

    public T Prepare<T>(ClaimsPrincipal user, string area, Func<T> prepare, Func<T, Guid> identifier) where T : notnull
    {
        lock (gate)
        {
            foreach (var key in entries.Where(p => p.Value.Expires <= time.GetUtcNow()).Select(p => p.Key).ToArray()) entries.Remove(key);
            if (entries.Count >= 1600 || entries.Values.Count(e => e.Owner == Owner(user)) >= 16) throw new CommandRejected(429, "mcp_draft_limit");
            var result = prepare();
            Add(user, area, identifier(result), result);
            return result;
        }
    }

    public object Take(ClaimsPrincipal user, string area, Guid id)
    {
        lock (gate)
        {
            if (!entries.TryGetValue((area, id), out var entry) || entry.Owner != Owner(user) || entry.Expires <= time.GetUtcNow())
                throw new CommandRejected(409, "mcp_draft_unavailable");
            entries.Remove((area, id)); // Consume before dispatch; uncertain writes must never replay.
            return entry.Value;
        }
    }

    public void Clear() { lock (gate) entries.Clear(); }
}
