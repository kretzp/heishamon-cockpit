using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cockpit.Integration;

public sealed class TelemetryOriginSecurityTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("https://cockpit.example", true)]
    [InlineData("https://COCKPIT.example:443", true)]
    [InlineData("https://other.example", false)]
    [InlineData("https://cockpit.example:444", false)]
    [InlineData("http://cockpit.example", false)]
    [InlineData("null", false)]
    [InlineData("https://user@cockpit.example", false)]
    [InlineData("https://cockpit.example/path", false)]
    [InlineData("https://cockpit.example/?x=1", false)]
    [InlineData("https://cockpit.example/#fragment", false)]
    [InlineData("https://cockpit.example, https://other.example", false)]
    public void RequiresExactOriginAndIgnoresUntrustedForwarding(string? origin, bool allowed)
    {
        var c = new DefaultHttpContext(); c.Request.Scheme = "https"; c.Request.Host = new("cockpit.example");
        c.Request.Headers["X-Forwarded-Host"] = "other.example";
        c.Request.Headers["X-Forwarded-Proto"] = "http";
        if (origin is not null) c.Request.Headers.Origin = origin;
        Assert.Equal(allowed, TelemetryOriginProtection.IsAllowed(c.Request));
        c.Request.Headers.Origin = new Microsoft.Extensions.Primitives.StringValues(["https://cockpit.example", "https://cockpit.example"]);
        Assert.False(TelemetryOriginProtection.IsAllowed(c.Request));
    }

    [Fact]
    public async Task CookieAuthenticatedHubRejectsForeignWebSocketsAndProtectsNegotiationBehindTrustedProxy()
    {
        var directory = Path.Combine(Path.GetTempPath(), "origin-security-" + Guid.NewGuid().ToString("N"));
        try {
            var users = new UserStore(Path.Combine(directory, "users.db"));
            users.CreateInitialAdmin("admin", "Only-for-isolated-tests-42");
            var builder = WebApplication.CreateBuilder(); builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(users); builder.Services.AddSingleton(new TelemetryAudience(true));
            builder.Services.AddSignalR(); builder.Services.AddSimulatorAuthentication(builder.Configuration, 5080);
            builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedProto);
            await using var app = builder.Build(); app.UseForwardedHeaders(); app.UseTelemetryOriginProtection();
            app.MapSimulatorControl(scalarCommands: false, loginRequired: true);
            app.MapHub<TelemetryHub>("/hubs/telemetry").RequireAuthorization(); await app.StartAsync();
            var address = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            var cookies = new CookieContainer();
            using var client = new HttpClient(new HttpClientHandler { CookieContainer = cookies }) { BaseAddress = address };
            var session = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/session");
            client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/v1/auth/login", new { username = "admin", password = "Only-for-isolated-tests-42" })).StatusCode);
            var socketAddress = new UriBuilder(address) { Scheme = "ws", Path = "/hubs/telemetry" }.Uri;
            using var good = new ClientWebSocket(); good.Options.Cookies = cookies; good.Options.SetRequestHeader("Origin", address.GetLeftPart(UriPartial.Authority));
            await good.ConnectAsync(socketAddress, default); Assert.Equal(WebSocketState.Open, good.State);
            using var bad = new ClientWebSocket(); bad.Options.Cookies = cookies; bad.Options.SetRequestHeader("Origin", "http://attacker.example");
            await Assert.ThrowsAsync<WebSocketException>(() => bad.ConnectAsync(socketAddress, default));
            Assert.Equal(HttpStatusCode.Forbidden, (await Negotiate("http://attacker.example", null)).StatusCode);
            var secureOrigin = new UriBuilder(address) { Scheme = "https" }.Uri.GetLeftPart(UriPartial.Authority);
            Assert.Equal(HttpStatusCode.OK, (await Negotiate(secureOrigin, "https")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Negotiate(secureOrigin, null)).StatusCode);
            async Task<HttpResponseMessage> Negotiate(string origin, string? forwarded) {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/hubs/telemetry/negotiate?negotiateVersion=1");
                request.Headers.Add("Origin", origin); if (forwarded is not null) request.Headers.Add("X-Forwarded-Proto", forwarded);
                return await client.SendAsync(request);
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
