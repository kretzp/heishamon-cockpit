public static class TelemetryOriginProtection
{
    public static bool IsAllowed(HttpRequest request)
    {
        var origins = request.Headers.Origin;
        // Native clients need not send Origin. Browsers supply it for WebSockets;
        // this supplements authentication and never replaces it.
        if (origins.Count == 0) return true;
        if (origins.Count != 1 || !Uri.TryCreate(origins[0], UriKind.Absolute, out var origin)
            || origin.Scheme is not ("http" or "https") || origin.UserInfo.Length != 0
            || origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0
            || !Uri.TryCreate($"{request.Scheme}://{request.Host.ToUriComponent()}", UriKind.Absolute, out var expected)) return false;
        return Uri.Compare(origin, expected, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;
    }

    public static void UseTelemetryOriginProtection(this WebApplication app) => app.Use(async (context, next) => {
        // Use the effective scheme/host after trusted forwarding, never raw
        // X-Forwarded-* values. Cover negotiation and every SignalR transport.
        if (context.Request.Path.StartsWithSegments("/hubs/telemetry", StringComparison.OrdinalIgnoreCase) && !IsAllowed(context.Request)) {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next(context);
    });
}
