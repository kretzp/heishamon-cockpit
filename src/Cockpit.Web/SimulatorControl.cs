using Microsoft.AspNetCore.DataProtection;
using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;

public sealed record ControlAccount(string Username, string Role, string PasswordHash);
public sealed record LoginInput(string Username, string Password, bool RememberMe = false);
public sealed record LoginSession(string Id, DateTimeOffset Expires);
public sealed record Confirmation(bool Confirmed);
public sealed class SimulatorUsers(UserStore users, TimeProvider? timeProvider = null)
{
    private readonly ConcurrentDictionary<string, (string Username, long Version, DateTimeOffset Expires)> sessions = new();
    private readonly object sessionGate = new();
    public const int SessionsPerAccount = 100;
    // Bound attempts across addresses without keeping an unbounded list of submitted names.
    private readonly Dictionary<string, (DateTimeOffset Until, int Attempts)> attempts = new(StringComparer.Ordinal);
    public UserAccount? Verify(LoginInput input, bool certificateAccepted = true)
    {
        if (input.Username is not { Length: > 0 and <= 64 }) return null;
        var now = clock.GetUtcNow();
        lock (attempts)
        {
            if (attempts.TryGetValue(input.Username, out var current) && current.Until > now)
            {
                if (current.Attempts >= 5) throw new CommandRejected(429, "login_throttled");
                attempts[input.Username] = (current.Until, current.Attempts + 1);
            }
            else
            {
                if (attempts.Count >= 1024)
                {
                    foreach (var name in attempts.Where(x => x.Value.Until <= now).Select(x => x.Key).ToArray())
                        attempts.Remove(name);
                }
                if (attempts.Count >= 1024) throw new CommandRejected(429, "login_throttled");
                attempts[input.Username] = (now.AddMinutes(1), 1);
            }
        }
        var result = users.Verify(input.Username, input.Password);
        if (!certificateAccepted) return null;
        if (result is not null) { lock (attempts) attempts.Remove(input.Username); }
        return result;
    }
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    public LoginSession CreateSession(UserAccount account, bool rememberMe = false)
    {
        var now = clock.GetUtcNow();
        var expires = rememberMe ? now.AddDays(30) : now.AddMinutes(30);
        var id = (rememberMe ? "p_" : "s_") + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        if (rememberMe) users.RememberSession(id, account, expires, now);
        else
        {
            lock (sessionGate)
            {
                foreach (var pair in sessions.Where(p => p.Value.Expires <= now
                    || p.Value.Username == account.Username && p.Value.Version != account.Version)) sessions.TryRemove(pair.Key, out _);
                if (sessions.Count(p => p.Value.Username == account.Username) >= SessionsPerAccount)
                    throw new CommandRejected(429, "session_limit");
                sessions[id] = (account.Username, account.Version, expires);
            }
        }
        return new(id, expires);
    }
    public bool Valid(string? id)
    {
        if (id is null || id.Length != 66 || id.Skip(2).Any(c => c is not (>= '0' and <= '9') && c is not (>= 'A' and <= 'F'))) return false;
        if (id.StartsWith("p_", StringComparison.Ordinal)) return users.ValidRememberedSession(id, clock.GetUtcNow());
        if (!sessions.TryGetValue(id, out var session) || session.Expires <= clock.GetUtcNow()) return false;
        var account = users.Find(session.Username);
        return account is { Disabled: false } && account.Version == session.Version;
    }
    public void Revoke(string? id)
    {
        if (id is null) return;
        sessions.TryRemove(id, out _);
        if (id.StartsWith("p_", StringComparison.Ordinal)) users.RevokeRememberedSession(id);
    }
}

public static class SimulatorControl
{
    public static void AddSimulatorAuthentication(this IServiceCollection services, IConfiguration configuration, int port, bool requireHttps = false, string? keyDirectory = null)
    {
        var certificates = new ClientCertificatePolicy(configuration);
        services.AddSingleton(certificates);
        services.AddSingleton<SimulatorUsers>();
        services.AddSingleton<CockpitWriteLimiter>();
        services.AddSingleton<McpOperationGate>();
        if (keyDirectory is not null)
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(keyDirectory);
            else
            {
                Directory.CreateDirectory(keyDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                if ((File.GetUnixFileMode(keyDirectory) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                    throw new InvalidOperationException("The authentication key directory must be accessible only to its owner.");
            }
            var keys = services.AddDataProtection().SetApplicationName("heishamon-cockpit-auth")
                .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
            KeyProtection.Configure(keys, configuration);
        }
        services.AddAntiforgery(o => { o.HeaderName = "X-CSRF-TOKEN"; o.Cookie.Name = "Cockpit.Csrf." + port; o.Cookie.SameSite = SameSiteMode.Strict; o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = requireHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest; });
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => {
            o.Cookie.Name = "Cockpit.Simulator." + port; o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = requireHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(30); o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnValidatePrincipal = c => {
                if (!certificates.Allows(c.Principal?.Identity?.Name, c.HttpContext.Connection.ClientCertificate)
                    || !c.HttpContext.RequestServices.GetRequiredService<SimulatorUsers>().Valid(c.Principal?.FindFirstValue("sid"))) c.RejectPrincipal();
                return Task.CompletedTask;
            };
        });
        services.AddAuthorization(o => { o.AddPolicy("simulator-operator", p => p.RequireAuthenticatedUser().RequireRole("writer", "admin")); o.AddPolicy("admin", p => p.RequireAuthenticatedUser().RequireRole("admin")); });
        services.AddRateLimiter(o => {
            o.RejectionStatusCode = 429;
            o.AddPolicy("login", context => {
                // Use the trusted socket/forwarded-header middleware result, never raw headers.
                var address = context.Connection.RemoteIpAddress;
                if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
                return RateLimitPartition.GetFixedWindowLimiter(address?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions {
                    PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                });
            });
            o.AddPolicy("commands", context => RateLimitPartition.Get("writes", _ => context.RequestServices.GetRequiredService<CockpitWriteLimiter>().Limiter));
            o.AddPolicy("mcp", context => RateLimitPartition.GetFixedWindowLimiter(
                (context.User.FindFirstValue("sub") ?? "anonymous") + ":" + context.User.FindFirstValue("oi_prst"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
    }
    public static void MapSimulatorControl(this WebApplication app, bool requireHttps = false, bool scalarCommands = true, bool loginRequired = false)
    {
        app.Use(async (context,next) => {
            if (requireHttps && !context.Request.IsHttps && (loginRequired && (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs")) || context.Request.Path.StartsWithSegments("/api/v1/auth") || context.Request.Path.StartsWithSegments("/api/v1/settings") || context.Request.Path.StartsWithSegments("/api/v1/users") || context.Request.Path.StartsWithSegments("/api/v1/commands") || context.Request.Path.StartsWithSegments("/api/v1/heating-curve")))
            { context.Response.StatusCode = 403; return; }
            await next(context);
        });
        app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter();
        app.Use(async (context, next) => {
            try {
                if (context.Request.Method == "POST" && (context.Request.Path.StartsWithSegments("/api/v1/auth") || context.Request.Path.StartsWithSegments("/api/v1/settings") || context.Request.Path.StartsWithSegments("/api/v1/users") || context.Request.Path.StartsWithSegments("/api/v1/commands") || context.Request.Path.StartsWithSegments("/api/v1/heating-curve")))
                    await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                await next(context);
            } catch (AntiforgeryValidationException) {
                await Results.Problem(statusCode: 400, title: "Ungültiger Sitzungsschutz.", extensions: new Dictionary<string,object?> { ["errorCode"] = "csrf_invalid" }).ExecuteAsync(context);
            } catch (CommandRejected error) {
                await Results.Problem(statusCode: error.Status, title: "Anfrage nicht ausgeführt.", extensions: new Dictionary<string,object?> { ["errorCode"] = error.Code }).ExecuteAsync(context);
            }
        });
        app.MapGet("/api/v1/auth/session", (HttpContext c, IAntiforgery csrf) => Results.Ok(new {
            loginRequired, authenticated = c.User.Identity?.IsAuthenticated == true, username = c.User.Identity?.Name,
            role = c.User.FindFirstValue(ClaimTypes.Role), csrfToken = csrf.GetAndStoreTokens(c).RequestToken
        }));
        app.MapPost("/api/v1/auth/login", async (LoginInput input, HttpContext c, SimulatorUsers users) => {
            var certificates = c.RequestServices.GetRequiredService<ClientCertificatePolicy>();
            var account = users.Verify(input, certificates.Allows(input.Username, c.Connection.ClientCertificate));
            if (account is null)
            {
                app.Logger.LogWarning("Login rejected. Trace {TraceId}", c.TraceIdentifier);
                return Results.Unauthorized();
            }
            users.Revoke(c.User.FindFirstValue("sid"));
            var session = users.CreateSession(account, input.RememberMe);
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, account.Username), new Claim(ClaimTypes.Role, account.Role), new Claim("sid", session.Id) }, CookieAuthenticationDefaults.AuthenticationScheme);
            await c.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = input.RememberMe, ExpiresUtc = session.Expires, AllowRefresh = false }); return Results.NoContent();
        }).RequireRateLimiting("login");
        app.MapPost("/api/v1/auth/logout", async (HttpContext c, SimulatorUsers users) => {
            users.Revoke(c.User.FindFirstValue("sid")); await c.SignOutAsync(); return Results.NoContent();
        }).RequireAuthorization();
        var userApi = app.MapGroup("/api/v1/users").RequireAuthorization("admin");
        userApi.MapGet("", (UserStore users) => Results.Ok(users.List()));
        userApi.MapPost("", (CreateUserInput input, UserStore users, HttpContext context) => {
            users.Create(input.Username, input.Password, input.Role);
            app.Logger.LogWarning("Account created by {Actor}, role {Role}, trace {TraceId}",
                context.User.Identity?.Name, UserStore.RequireRole(input.Role), context.TraceIdentifier);
            return Results.NoContent();
        }).RequireRateLimiting("commands");
        userApi.MapPost("/{username}", (string username, UpdateUserInput input, UserStore users, HttpContext context) => {
            users.Update(username, input);
            app.Logger.LogWarning("Account updated by {Actor}, role {Role}, disabled {Disabled}, trace {TraceId}",
                context.User.Identity?.Name, UserStore.RequireRole(input.Role), input.Disabled, context.TraceIdentifier);
            return Results.NoContent();
        }).RequireRateLimiting("commands");
        if (!scalarCommands) return;
        var group = app.MapGroup("/api/v1/commands").RequireAuthorization();
        group.MapGet("/context", (string commandType, CommandService commands) => commands.Context(commandType));
        group.MapGet("", (CommandService commands) => commands.List());
        group.MapGet("/{id:guid}", (Guid id, CommandService commands) => commands.Get(id));
        group.MapPost("", (CommandRequest request, HttpContext c, CommandService commands) => Results.Ok(commands.Prepare(c.User.Identity!.Name!, request))).RequireAuthorization("simulator-operator").RequireRateLimiting("commands");
        group.MapPost("/{id:guid}/confirm", async (Guid id, Confirmation confirmation, HttpContext c, CommandService commands) => {
            if (!confirmation.Confirmed) throw new CommandRejected(422,"confirmation_required");
            return Results.Accepted($"/api/v1/commands/{id}", await commands.ConfirmAsync(c.User.Identity!.Name!, id));
        }).RequireAuthorization("simulator-operator").RequireRateLimiting("commands");
        group.MapPost("/{id:guid}/cancel", (Guid id, HttpContext c, CommandService commands) => Results.Ok(commands.Cancel(c.User.Identity!.Name!, id))).RequireAuthorization("simulator-operator").RequireRateLimiting("commands");
    }
}
public sealed class CommandWorker(CommandService commands, ILogger<CommandWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (await timer.WaitForNextTickAsync(token))
            try { commands.Tick(); }
            catch (CommandRejected) { logger.LogError("Command audit unavailable; commands disabled."); }
    }
}
