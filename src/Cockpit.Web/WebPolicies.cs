using Cockpit.Application;

public static class WebPolicies
{
    public static void MapRelayCommand(this WebApplication app) =>
        app.MapPost("/api/v1/commands/relays/{relay}", async (string relay, RelayInput input, RelayService relays) =>
            Results.Ok(new { confirmed = await relays.SwitchAsync(relay, input.Value) }))
            .RequireAuthorization("simulator-operator").RequireRateLimiting("commands");

    public static void UseCockpitHeaders(this WebApplication app) =>
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            // Use only URI-normalized authority components in CSP, never a raw Host header.
            var socket = "";
            if (Uri.TryCreate($"{(context.Request.IsHttps ? "wss" : "ws")}://{context.Request.Host.ToUriComponent()}", UriKind.Absolute, out var address)
                && address.UserInfo.Length == 0 && address.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
                socket = " " + address.GetLeftPart(UriPartial.Authority);
            context.Response.Headers["Content-Security-Policy"] = $"default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'{socket}; frame-ancestors 'none'; object-src 'none'; base-uri 'self'";
            context.Response.Headers["X-XSS-Protection"] = "0";
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            await next();
        });
}
