using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cockpit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cockpit.Integration;

public sealed class McpSettingsTests
{
    [Fact]
    public async Task McpWritesDefaultOffAndOnlyAdminWithCsrfCanChangeThem()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mcp-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var users = new UserStore(Path.Combine(directory, "users.db"));
            const string password = "Isolated-Mcp-Password-42";
            users.CreateInitialAdmin("admin", password);
            users.Create("writer", password, "writer");
            users.Create("reader", password, "reader");
            var path = Path.Combine(directory, "settings.json");
            var settings = new AppSettingsStore(path, 700);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(users);
            builder.Services.AddSingleton(settings);
            builder.Services.AddSimulatorAuthentication(builder.Configuration, 5080);
            await using var app = builder.Build();
            app.MapSimulatorControl(scalarCommands: false);
            app.MapMcpWriteSettings();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient(new HttpClientHandler { CookieContainer = new() }) { BaseAddress = new Uri(address) };
            var initial = await client.GetFromJsonAsync<JsonElement>("/api/v1/settings/mcp");
            Assert.False(initial.GetProperty("allowWrites").GetBoolean());
            Assert.False(initial.GetProperty("enabled").GetBoolean());
            foreach (var username in new[] { "anonymous", "reader", "writer", "admin" })
            {
                using var userClient = new HttpClient(new HttpClientHandler { CookieContainer = new() }) { BaseAddress = new Uri(address) };
                async Task<string> Csrf() => (await userClient.GetFromJsonAsync<JsonElement>("/api/v1/auth/session")).GetProperty("csrfToken").GetString()!;
                if (username != "anonymous")
                {
                    userClient.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await Csrf());
                    Assert.Equal(HttpStatusCode.NoContent, (await userClient.PostAsJsonAsync("/api/v1/auth/login", new { username, password })).StatusCode);
                    userClient.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
                }
                var body = new { enabled = true, allowWrites = true, revision = 0 };
                if (username == "admin") Assert.Equal(HttpStatusCode.BadRequest, (await userClient.PostAsJsonAsync("/api/v1/settings/mcp", body)).StatusCode);
                userClient.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await Csrf());
                Assert.Equal(username == "admin" ? HttpStatusCode.OK : username == "anonymous" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden,
                    (await userClient.PostAsJsonAsync("/api/v1/settings/mcp", body)).StatusCode);
                if (username == "admin") Assert.Equal(HttpStatusCode.Conflict, (await userClient.PostAsJsonAsync("/api/v1/settings/mcp", body)).StatusCode);
            }
            var persisted = JsonSerializer.SerializeToElement(new AppSettingsStore(path, 700).Read());
            Assert.True(persisted.GetProperty("McpAllowWrites").GetBoolean());
            Assert.True(persisted.GetProperty("McpEnabled").GetBoolean());
            await app.StopAsync();
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
