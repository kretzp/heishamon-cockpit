using System.Collections.Immutable;
using Microsoft.AspNetCore;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

public static class McpOAuth
{
    public sealed record ClientInput(string ClientId, string DisplayName, string RedirectUri);
    private const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    public static void MapMcpOAuth(this WebApplication app)
    {
        app.MapGet("/connect/authorize", ShowAuthorization);
        app.MapPost("/connect/authorize", SubmitAuthorization);
        app.MapPost("/connect/token", Exchange).RequireRateLimiting("login");
        var clients = app.MapGroup("/api/v1/settings/mcp/clients").RequireAuthorization("admin");
        clients.MapGet("", async (IOpenIddictApplicationManager applications, CancellationToken token) => {
            var result = new List<object>();
            await foreach (var application in applications.ListAsync(cancellationToken: token))
                result.Add(new { clientId = await applications.GetClientIdAsync(application, token), displayName = await applications.GetDisplayNameAsync(application, token),
                    redirectUris = await applications.GetRedirectUrisAsync(application, token) });
            return Results.Ok(result);
        });
        clients.MapPost("", async (ClientInput input, IOpenIddictApplicationManager applications, CancellationToken token) => {
            if (string.IsNullOrWhiteSpace(input.ClientId) || input.ClientId.Length > 64 || input.ClientId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))
                || string.IsNullOrWhiteSpace(input.DisplayName) || input.DisplayName.Length > 80 || input.DisplayName.Any(char.IsControl)
                || !Uri.TryCreate(input.RedirectUri, UriKind.Absolute, out var redirect) || !string.IsNullOrEmpty(redirect.Fragment) || !string.IsNullOrEmpty(redirect.UserInfo)
                || redirect.Scheme != "https" && !(redirect.Scheme == "http" && redirect.IsLoopback))
                return Results.BadRequest(new { errorCode = "invalid_mcp_client" });
            if (await applications.FindByClientIdAsync(input.ClientId, token) is not null) return Results.Conflict(new { errorCode = "mcp_client_exists" });
            await applications.CreateAsync(new OpenIddictApplicationDescriptor {
                ClientId = input.ClientId, DisplayName = input.DisplayName, ClientType = ClientTypes.Public, ConsentType = ConsentTypes.Explicit,
                RedirectUris = { redirect },
                Permissions = { Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken, Permissions.ResponseTypes.Code, Permissions.Prefixes.Scope + "cockpit.read",
                    Permissions.Prefixes.Scope + "cockpit.control", Permissions.Prefixes.Scope + "cockpit.settings",
                    Permissions.Prefixes.Resource + app.Services.GetRequiredService<McpAddress>().Resource.AbsoluteUri },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            }, token);
            return Results.NoContent();
        }).RequireRateLimiting("commands");
        clients.MapPost("/{clientId}/revoke", async (string clientId, IOpenIddictApplicationManager applications,
            IOpenIddictAuthorizationManager authorizations, CancellationToken token) => {
            var application = await applications.FindByClientIdAsync(clientId, token);
            if (application is null) return Results.NotFound();
            var id = await applications.GetIdAsync(application, token);
            await foreach (var authorization in authorizations.FindAsync(subject: null, client: id, status: Statuses.Valid, type: null, scopes: null, cancellationToken: token))
                await authorizations.TryRevokeAsync(authorization, token);
            return Results.NoContent();
        }).RequireRateLimiting("commands");
        // Same-origin script uses the existing login API and its CSRF protection.
        app.MapGet("/mcp/login.js", () => Results.Text(LoginScript, "text/javascript"));
    }

    private static async Task<IResult> SubmitAuthorization(HttpContext context, UserStore users, IAntiforgery csrf,
        IOpenIddictApplicationManager applications, IOpenIddictAuthorizationManager authorizations)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException();
        var cookie = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var account = cookie.Succeeded ? users.Find(cookie.Principal!.Identity!.Name!) : null;
        var client = await applications.FindByClientIdAsync(request.ClientId!) ?? throw new InvalidOperationException();
        try { await csrf.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Results.BadRequest(); }
        if (account is not { Disabled: false }) return Results.Unauthorized();
        var form = await context.Request.ReadFormAsync();
        if (form["decision"] != "allow") return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?> {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.AccessDenied }), [Scheme]);
        var requested = request.GetScopes();
        if (!requested.Contains("cockpit.read") || requested.Any(s => s is not ("cockpit.read" or "cockpit.control" or "cockpit.settings" or "offline_access"))
            || requested.Contains("cockpit.control") && account.Role is not ("writer" or "admin")
            || requested.Contains("cockpit.settings") && account.Role != "admin") return Results.Forbid(authenticationSchemes: [Scheme]);
        var identity = new ClaimsIdentity(Scheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, account.Username).SetClaim(Claims.Name, account.Username)
            .SetClaim("account_version", account.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        identity.SetScopes(requested); identity.SetResources(context.RequestServices.GetRequiredService<McpAddress>().Resource.AbsoluteUri);
        var authorization = await authorizations.CreateAsync(identity, account.Username, (await applications.GetIdAsync(client))!,
            AuthorizationTypes.Permanent, requested);
        identity.SetAuthorizationId(await authorizations.GetIdAsync(authorization));
        identity.SetDestinations(_ => [Destinations.AccessToken]);
        return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: Scheme);
    }

    private static async Task<IResult> ShowAuthorization(HttpContext context, UserStore users, IAntiforgery csrf,
        IOpenIddictApplicationManager applications)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException();
        var cookie = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var account = cookie.Succeeded ? users.Find(cookie.Principal!.Identity!.Name!) : null;
        var client = await applications.FindByClientIdAsync(request.ClientId!) ?? throw new InvalidOperationException();
        var tokens = csrf.GetAndStoreTokens(context);
        var clientName = await applications.GetDisplayNameAsync(client) ?? request.ClientId!;
        string E(string? value) => HtmlEncoder.Default.Encode(value ?? "");
        var hidden = string.Join("", context.Request.Query.SelectMany(p => p.Value.Select(value => $"<input type=hidden name=\"{E(p.Key)}\" value=\"{E(value)}\">")));
        var content = account is null
            ? "<form id=login><label>Benutzername / Username <input name=username autocomplete=username required maxlength=64></label><label>Passwort / Password <input name=password type=password autocomplete=current-password required maxlength=128></label><button>Anmelden / Sign in</button><p id=error role=alert></p></form><script src=/mcp/login.js defer></script>"
            : $"<p>{E(account.Username)} → {E(clientName)}</p><p>Berechtigungen / Permissions: {E(string.Join(", ", request.GetScopes()))}</p><p>Der Client erhält diese Rechte bis zum Widerruf. / The client receives these permissions until revoked.</p><form method=post>{hidden}<input type=hidden name=\"{E(tokens.FormFieldName)}\" value=\"{E(tokens.RequestToken)}\"><button name=decision value=allow>Erlauben / Allow</button><button name=decision value=deny>Ablehnen / Deny</button></form>";
        // Chromium also checks the redirect after consent against form-action.
        // OpenIddict has already validated this client's exact redirect URI.
        var callbackOrigin = new Uri(request.RedirectUri!).GetLeftPart(UriPartial.Authority);
        context.Response.Headers.ContentSecurityPolicy = $"default-src 'none'; script-src 'self'; connect-src 'self'; form-action 'self' {callbackOrigin}; frame-ancestors 'none'; base-uri 'none'";
        context.Response.Headers.CacheControl = "no-store";
        return Results.Content($"<!doctype html><html lang=de><meta charset=utf-8><meta name=viewport content='width=device-width'><title>Cockpit MCP</title><h1>Cockpit MCP</h1>{content}</html>", "text/html");
    }

    private static async Task<IResult> Exchange(HttpContext context, UserStore users)
    {
        var authentication = await context.AuthenticateAsync(Scheme);
        var principal = authentication.Principal;
        var account = principal is null ? null : users.Find(principal.GetClaim(Claims.Subject) ?? "");
        if (!authentication.Succeeded || account is not { Disabled: false } || principal!.GetClaim("account_version") != account.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
            return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?> {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant }), [Scheme]);
        return Results.SignIn(principal!, authenticationScheme: Scheme);
    }

    private const string LoginScript = """
        document.getElementById('login').addEventListener('submit', async event => {
          event.preventDefault();
          const form = event.target, button = form.querySelector('button');
          button.disabled = true;
          try {
            const sessionResponse = await fetch('/api/v1/auth/session', {cache:'no-store'});
            if (!sessionResponse.ok) throw Error();
            const session = await sessionResponse.json();
            const response = await fetch('/api/v1/auth/login', {method:'POST', headers:{'Content-Type':'application/json','X-CSRF-TOKEN':session.csrfToken},
              body:JSON.stringify({username:form.elements.username.value,password:form.elements.password.value})});
            form.elements.password.value = '';
            if (!response.ok) throw Error();
            location.reload();
          } catch { document.getElementById('error').textContent = 'Anmeldung fehlgeschlagen / Sign in failed'; }
          finally { button.disabled = false; }
        });
        """;
}
