using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cockpit.Application;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Cockpit.Simulator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Cockpit.Integration;

public sealed class McpProtocolTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Journal : ICommandJournal
    {
        private readonly Dictionary<Guid, CommandRecord> records = new();
        public IReadOnlyList<CommandRecord> Read() => records.Values.ToArray();
        public void Save(CommandRecord record) => records[record.Id] = record;
    }
    private sealed class Sender : ISimulatorCommands
    {
        public int Count;
        public void SetValue(string key, double value) => Count++;
    }
    private sealed class Host : IAsyncDisposable
    {
        public bool Matrix { get; init; }
        public bool StrictReplay { get; init; }
        public bool ExtendedControls { get; init; }
        public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), "mcp-protocol-" + Guid.NewGuid().ToString("N"));
        public UserStore Users { get; private set; } = null!;
        public AppSettingsStore Settings { get; private set; } = null!;
        public WebApplication App { get; private set; } = null!;
        public Uri Address { get; private set; } = null!;
        public TelemetryStore Telemetry { get; private set; } = null!;
        public CommandService Commands { get; private set; } = null!;
        public Sender Sender { get; } = new();
        public Clock Clock { get; } = new();
        public const string Password = "Isolated-Protocol-Password-42";
        public async Task Start()
        {
            if (Address is null)
            {
                var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); listener.Start();
                var selectedPort = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
                Address = new Uri($"http://127.0.0.1:{selectedPort}/");
            }
            var port = Address.Port;
            Users = new UserStore(Path.Combine(DirectoryPath, "users.db"));
            if (!Users.HasUsers()) { Users.CreateInitialAdmin("admin", Password); Users.Create("reader", Password, "reader"); }
            Settings = new AppSettingsStore(Path.Combine(DirectoryPath, "settings.json"), 700);
            var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls(Address.AbsoluteUri);
            builder.Services.AddSingleton(Users); builder.Services.AddSingleton(Settings);
            Telemetry = new TelemetryStore(SourceKind.Simulator, clock: Clock); SimulatorSource.Apply(Telemetry, "no-error");
            Commands = new CommandService(Telemetry, new Journal(), new SimulatorCommandTransport(Sender), new CommandPolicy(ExtendedControlsEnabled: ExtendedControls), Clock);
            builder.Services.AddSingleton(Telemetry); builder.Services.AddSingleton(Commands);
            builder.Services.AddSingleton(new CurveService(Telemetry, "simulator"));
            builder.Services.AddSingleton<IHistoryStore>(new SqliteHistoryStore(Path.Combine(DirectoryPath, "history.db"), SourceKind.Simulator, new()));
            builder.Services.AddSingleton(sp => new HistoryWorker(sp.GetRequiredService<IHistoryStore>(), sp.GetRequiredService<TelemetryStore>(), sp.GetService<ILogger<HistoryWorker>>()));
            builder.Services.AddSingleton(new McpRuntime("simulator", true, () => new { source = "simulator" }));
            builder.Services.AddSimulatorAuthentication(builder.Configuration, port);
            if (ExtendedControls) builder.Configuration["Mcp:RequireBrowserApproval"] = "true";
            builder.Services.AddCockpitMcp(DirectoryPath, Address, true);
            if (StrictReplay)
                builder.Services.PostConfigure<OpenIddict.Server.OpenIddictServerOptions>(o => o.RefreshTokenReuseLeeway = null);
            if (Matrix)
            {
                Users.Create("writer", Password, "writer");
                builder.Services.AddSingleton<ControlSendGate>();
                builder.Services.AddSingleton<ControlSetupStore>(_ => throw new InvalidOperationException());
                builder.Services.AddSingleton<MqttSettingsStore>(_ => throw new InvalidOperationException());
                builder.Services.AddSingleton<RelayService>(_ => throw new InvalidOperationException());
            }
            App = builder.Build();
            App.UseCockpitHeaders();
            await App.InitializeCockpitMcpAsync(); App.UseCockpitMcpGate(false);
            App.MapSimulatorControl(scalarCommands: Matrix);
            if (Matrix)
            {
                App.MapHeatingCurve(true);
                App.MapSettings(true, new(), "simulator");
                App.MapPlantModelSettings(true);
                App.MapControlSetup("simulator", false, false);
                App.MapMqttSettings(false, "simulator");
                App.MapRelayCommand();
            }
            App.MapMcpWriteSettings(); App.MapCockpitMcp();
            await App.StartAsync();
        }
        public HttpClient Client() => new(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new() }) { BaseAddress = Address };
        public async ValueTask DisposeAsync()
        {
            if (App is not null) { await App.StopAsync(); await App.DisposeAsync(); }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath, true);
        }
    }
    private static async Task Login(HttpClient client, string username)
    {
        var session = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/session");
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/v1/auth/login", new { username, password = Host.Password })).StatusCode);
        session = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/session");
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());
    }
    private static async Task<string> Grant(HttpClient browser, string scopes = "cockpit.read cockpit.control cockpit.settings offline_access") =>
        (await GrantTokens(browser, scopes)).GetProperty("access_token").GetString()!;

    private static async Task<JsonElement> GrantTokens(HttpClient browser, string scopes)
    {
        var verifier = Base64UrlTextEncoder.Encode(RandomNumberGenerator.GetBytes(48));
        var arguments = new Dictionary<string, string?> { ["client_id"] = "test-client", ["response_type"] = "code", ["redirect_uri"] = "http://127.0.0.1:19999/callback",
            ["scope"] = scopes, ["resource"] = new Uri(browser.BaseAddress!, "/mcp").AbsoluteUri, ["state"] = "test-state", ["code_challenge_method"] = "S256", ["code_challenge"] = Base64UrlTextEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) };
        var url = QueryHelpers.AddQueryString("/connect/authorize", arguments);
        var wrongResource = new Dictionary<string, string?>(arguments) { ["resource"] = "https://unregistered.invalid/mcp" };
        using var rejected = await browser.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", wrongResource));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("invalid_target", await rejected.Content.ReadAsStringAsync());
        var page = await browser.GetAsync(url);
        Assert.True(page.StatusCode == HttpStatusCode.OK, await page.Content.ReadAsStringAsync());
        var html = await page.Content.ReadAsStringAsync();
        var policy = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("form-action 'self' http://127.0.0.1:19999;", policy);
        Assert.Contains("default-src 'none'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        var csrf = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(csrf);
        var form = arguments.ToDictionary(p => p.Key, p => p.Value!);
        form["decision"] = "allow"; form["__RequestVerificationToken"] = WebUtility.HtmlDecode(csrf);
        // A GET may show consent but must never grant it, even with an allow decision.
        using var getConsent = await browser.GetAsync(url + "&decision=allow");
        Assert.Equal(HttpStatusCode.OK, getConsent.StatusCode);
        Assert.Null(getConsent.Headers.Location);
        // Login installs a CSRF header; remove it to exercise the form-token boundary.
        var csrfHeaders = browser.DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").ToArray();
        browser.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        var noCsrf = new Dictionary<string, string>(form);
        noCsrf.Remove("__RequestVerificationToken");
        using var missingCsrf = await browser.PostAsync("/connect/authorize", new FormUrlEncodedContent(noCsrf));
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        var response = await browser.PostAsync("/connect/authorize", new FormUrlEncodedContent(form));
        browser.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrfHeaders);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var query = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
        Assert.True(query.ContainsKey("code"), response.Headers.Location.ToString());
        var token = await browser.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string> {
            ["grant_type"] = "authorization_code", ["code"] = query["code"]!, ["client_id"] = "test-client", ["redirect_uri"] = arguments["redirect_uri"]!, ["code_verifier"] = verifier, ["resource"] = arguments["resource"]! }));
        var result = await token.Content.ReadAsStringAsync();
        Assert.True(token.IsSuccessStatusCode, result);
        using var tokens = JsonDocument.Parse(result);
        return tokens.RootElement.Clone();
    }

    private static void AssertHeaders(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        foreach (var header in new[] { "Referrer-Policy", "X-XSS-Protection", "Permissions-Policy", "Cross-Origin-Resource-Policy" })
            Assert.True(response.Headers.Contains(header), header);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("reader")]
    [InlineData("writer")]
    [InlineData("admin")]
    public async Task BrowserWritesCheckRoleBeforeCsrf(string? role)
    {
        await using var host = new Host { Matrix = true };
        await host.Start();
        using var browser = host.Client();
        if (role != null) await Login(browser, role);
        browser.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        var id = Guid.NewGuid();
        string[] admin = ["users", "users/reader", "settings", "settings/control", "settings/mqtt", "settings/plant-model",
            "settings/mcp", "settings/mcp/clients", "settings/mcp/clients/test-client/revoke"];
        string[] writes = ["commands", $"commands/{id}/confirm", $"commands/{id}/cancel", "commands/relays/1",
            "heating-curve/commands", $"heating-curve/commands/{id}/confirm", $"heating-curve/commands/{id}/cancel"];
        foreach (var route in admin.Concat(writes).Append("auth/logout").Append("auth/login"))
        {
            var expected = route == "auth/login" ? 400 : role == null ? 401 : route == "auth/logout" ? 400 :
                role == "admin" || role == "writer" && writes.Contains(route) ? 400 : 403;
            using var response = await browser.PostAsJsonAsync("/api/v1/" + route, new { });
            Assert.True((int)response.StatusCode == expected, $"{role} {route}: {response.StatusCode}");
            AssertHeaders(response);
            if (expected == 400) Assert.Contains("csrf_invalid", await response.Content.ReadAsStringAsync());
        }
        for (var n = 0; n < 5; n++)
        {
            using var response = await browser.PostAsJsonAsync("/api/v1/auth/login", new { });
            if (n == 4) { Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode); AssertHeaders(response); }
        }
        Assert.Equal(0, host.Sender.Count);
    }

    [Theory]
    [InlineData("revoke")]
    [InlineData("role")]
    [InlineData("disable")]
    [InlineData("replay")]
    public async Task RefreshedGrantRejectsInvalidationAndReplay(string action)
    {
        await using var host = new Host { StrictReplay = action == "replay" }; await host.Start();
        using var browser = host.Client();
        await Login(browser, "admin");
        (await browser.PostAsJsonAsync("/api/v1/settings/mcp", new { enabled = true, allowWrites = false, revision = 0 })).EnsureSuccessStatusCode();
        (await browser.PostAsJsonAsync("/api/v1/settings/mcp/clients", new {
            clientId = "test-client", displayName = "Isolated client", redirectUri = "http://127.0.0.1:19999/callback" })).EnsureSuccessStatusCode();
        var original = await GrantTokens(browser, "cockpit.read offline_access");
        using var client = host.Client();
        Task<HttpResponseMessage> Refresh(JsonElement grant) => client.PostAsync("/connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string> {
                ["client_id"] = "test-client", ["grant_type"] = "refresh_token",
                ["refresh_token"] = grant.GetProperty("refresh_token").GetString()! }));
        using var response = await Refresh(original);
        response.EnsureSuccessStatusCode();
        var renewed = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(original.GetProperty("refresh_token").GetString() == renewed.GetProperty("refresh_token").GetString());
        if (action == "replay")
        {
            using var duplicate = await Refresh(original);
            Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
            Assert.Contains("invalid_grant", await duplicate.Content.ReadAsStringAsync());
            return;
        }
        if (action == "revoke")
            (await browser.PostAsJsonAsync("/api/v1/settings/mcp/clients/test-client/revoke", new { })).EnsureSuccessStatusCode();
        else
        {
            host.Users.Create("backup", Host.Password, "admin");
            host.Users.Update("admin", new(action == "role" ? "reader" : "admin", action == "disable", null, host.Users.Find("admin")!.Version));
            using var api = host.Client();
            api.DefaultRequestHeaders.Authorization = new("Bearer", renewed.GetProperty("access_token").GetString());
            Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsJsonAsync("/mcp", new { })).StatusCode);
        }
        using var revoked = await Refresh(renewed);
        Assert.Equal(HttpStatusCode.BadRequest, revoked.StatusCode);
        using var replayed = await Refresh(original);
        Assert.Equal(HttpStatusCode.BadRequest, replayed.StatusCode);
    }
    private static async Task<JsonElement> Rpc(HttpClient client, string method, object parameters)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = parameters }) };
        request.Headers.Accept.ParseAdd("application/json"); request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        var response = await client.SendAsync(request); var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {text}");
        if (text.StartsWith("event:", StringComparison.Ordinal) || text.StartsWith("data:", StringComparison.Ordinal))
            text = text.Split('\n').Last(line => line.StartsWith("data: ", StringComparison.Ordinal))[6..];
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task BrowserApprovalExplainsRetentionReduction()
    {
        await using var host = new Host { ExtendedControls = true };
        await host.Start();
        host.Settings.Save(host.Settings.Read() with { McpEnabled = true, McpAllowWrites = true }, false);
        using var browser = host.Client();
        await Login(browser, "admin");
        (await browser.PostAsJsonAsync("/api/v1/settings/mcp/clients", new {
            clientId = "test-client", displayName = "Simulator", redirectUri = "http://127.0.0.1:19999/callback"
        })).EnsureSuccessStatusCode();
        using var mcp = host.Client();
        mcp.DefaultRequestHeaders.Authorization = new("Bearer", await Grant(browser));
        var result = await Rpc(mcp, "tools/call", new { name = "prepare_settings",
            arguments = new { plantName = "Simulator", retentionDays = 30, revision = host.Settings.Read().Revision, confirmReduction = true } });
        using var draft = JsonDocument.Parse(result.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!);
        var id = draft.RootElement.GetProperty("id").GetGuid();
        var page = await browser.GetStringAsync($"/api/v1/commands/mcp/settings/{id}");
        Assert.Contains("von 700 auf 30 Tage", page);
        Assert.Contains("Messwerte werden gelöscht", page);
        Assert.Equal(700, host.Settings.Read().RetentionDays);
    }

    [Theory]
    [InlineData("setQuietModePriority", "main/Quiet_Mode_Priority", 0)]
    [InlineData("setQuietModePriority", "main/Quiet_Mode_Priority", 1)]
    [InlineData("setHeatingRegulation", "main/Heating_Control", 0)]
    [InlineData("setHeatingRegulation", "main/Heating_Control", 1)]
    public async Task PriorityAndRegulationUseNormalMcpPermissionsAndExplicitSingleUseConfirmation(string commandType, string topic, int desired)
    {
        await using var host = new Host { ExtendedControls = true }; await host.Start();
        host.Telemetry.Receive(topic, (1 - desired).ToString());
        host.Settings.Save(host.Settings.Read() with { McpEnabled = true, McpAllowWrites = true }, false);
        using var browser = host.Client(); await Login(browser, "admin");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync("/api/v1/settings/mcp/clients",
            new { clientId = "test-client", displayName = "Extended simulator", redirectUri = "http://127.0.0.1:19999/callback" })).StatusCode);
        using var mcp = host.Client();
        static bool Failed(JsonElement response) => response.TryGetProperty("error", out _) ||
            response.GetProperty("result").TryGetProperty("isError", out var error) && error.GetBoolean();
        static JsonElement Payload(JsonElement response) => JsonDocument.Parse(response.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement.Clone();
        mcp.DefaultRequestHeaders.Authorization = new("Bearer", await Grant(browser, "cockpit.read"));
        host.Clock.Now += TimeSpan.FromSeconds(119.9);
        var contextResponse = await Rpc(mcp, "tools/call", new { name = "get_command_context", arguments = new { commandType } });
        Assert.False(Failed(contextResponse));
        var context = Payload(contextResponse);
        Assert.True(context.GetProperty("available").GetBoolean());
        var revision = context.GetProperty("expectedStateRevision").GetString();
        var arguments = new { commandType, desiredValue = desired, expectedStateRevision = revision, idempotencyKey = Guid.NewGuid() };
        Assert.True(Failed(await Rpc(mcp, "tools/call", new { name = "prepare_command", arguments })));
        Assert.Equal(0, host.Sender.Count);
        mcp.DefaultRequestHeaders.Authorization = new("Bearer", await Grant(browser, "cockpit.read cockpit.control"));
        host.Settings.Save(host.Settings.Read() with { McpAllowWrites = false }, false);
        Assert.True(Failed(await Rpc(mcp, "tools/call", new { name = "prepare_command", arguments })));
        host.Settings.Save(host.Settings.Read() with { McpAllowWrites = true }, false);
        Assert.True(Failed(await Rpc(mcp, "tools/call", new { name = "prepare_command", arguments = new {
            commandType, desiredValue = 2, expectedStateRevision = revision, idempotencyKey = Guid.NewGuid() } })));
        var prepared = await Rpc(mcp, "tools/call", new { name = "prepare_command", arguments });
        Assert.False(Failed(prepared));
        var draft = Payload(prepared);
        Assert.Equal(1 - desired, draft.GetProperty("oldValue").GetDouble());
        Assert.Equal(desired, draft.GetProperty("desiredValue").GetDouble());
        Assert.Equal(0, host.Sender.Count);
        var id = draft.GetProperty("id").GetGuid();
        Assert.True(Failed(await Rpc(mcp, "tools/call", new { name = "confirm_command", arguments = new { area = "scalar", id, confirmed = false } })));
        Assert.Equal(0, host.Sender.Count);
        var path = $"/api/v1/commands/mcp/scalar/{id}";
        Assert.True(Failed(await Rpc(mcp, "tools/call", new { name = "confirm_command", arguments = new { area = "scalar", id, confirmed = true } })));
        Assert.Equal(HttpStatusCode.Unauthorized, (await mcp.GetAsync(path)).StatusCode);
        var page = await browser.GetStringAsync(path);
        Assert.Contains(commandType, page);
        var challenge = Regex.Match(page, """name="challenge" value="([^"]+)""").Groups[1].Value;
        Assert.True(Guid.TryParse(challenge, out _));
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["challenge"] = challenge });
        browser.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync(path, form)).StatusCode);
        var csrf = Regex.Match(page, """name="__RequestVerificationToken" value="([^"]+)""").Groups[1].Value;
        using var approval = new FormUrlEncodedContent(new Dictionary<string, string> {
            ["challenge"] = challenge, ["__RequestVerificationToken"] = csrf });
        (await browser.PostAsync(path, approval)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync(path, approval)).StatusCode);
        Assert.Equal(0, host.Sender.Count);
        Assert.False(Failed(await Rpc(mcp, "tools/call", new { name = "confirm_command", arguments = new { area = "scalar", id, confirmed = true } })));
        Assert.Equal(1, host.Sender.Count);
        Assert.True(Failed(await Rpc(mcp, "tools/call", new { name = "confirm_command", arguments = new { area = "scalar", id, confirmed = true } })));
        Assert.Equal(1, host.Sender.Count);
        // Reproduce telemetry crossing the freshness boundary immediately after send.
        host.Clock.Now += TimeSpan.FromSeconds(.2); host.Commands.Tick();
        Assert.Equal(CommandState.Sent, host.Commands.Get(id).State);
        host.Telemetry.Receive("main/Error", Catalog.NoError);
        host.Telemetry.Receive(topic, desired.ToString()); host.Commands.Tick();
        Assert.Equal(CommandState.Sent, host.Commands.Get(id).State);
        host.Clock.Now += TimeSpan.FromSeconds(10); host.Commands.Tick();
        Assert.Equal(CommandState.ObservedMatchingState, host.Commands.Get(id).State);
    }

    [Fact]
    public async Task RealOAuthAndMcpEnforceSwitchesScopesAccountChangesAndGrantRevocation()
    {
        await using var host = new Host(); await host.Start();
        using var browser = host.Client();
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/.well-known/oauth-authorization-server")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsJsonAsync("/mcp", new { })).StatusCode);
        await Login(browser, "admin");
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/v1/settings/mcp", new { enabled = true, allowWrites = false, revision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync("/mcp", new { })).StatusCode); // browser cookie is insufficient
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/.well-known/oauth-authorization-server")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync("/api/v1/settings/mcp/clients", new { clientId = "test-client", displayName = "Isolated client", redirectUri = "http://127.0.0.1:19999/callback" })).StatusCode);
        var token = await Grant(browser);
        using var mcp = host.Client(); mcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var list = await Rpc(mcp, "tools/list", new { });
        var names = list.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToArray();
        Assert.Contains("get_snapshot", names); Assert.DoesNotContain("prepare_settings", names);
        var readSettings = await Rpc(mcp, "tools/call", new { name = "get_settings", arguments = new { } });
        Assert.False(readSettings.GetProperty("result").TryGetProperty("isError", out var readError) && readError.GetBoolean());
        var denied = await Rpc(mcp, "tools/call", new { name = "prepare_settings", arguments = new { plantName = "Forbidden", retentionDays = 700, revision = 1 } });
        Assert.True(denied.TryGetProperty("error", out _) || denied.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/v1/settings/mcp", new { enabled = true, allowWrites = true, revision = 1 })).StatusCode);
        list = await Rpc(mcp, "tools/list", new { });
        Assert.Contains(list.GetProperty("result").GetProperty("tools").EnumerateArray(), t => t.GetProperty("name").GetString() == "prepare_settings");
        var context = await Rpc(mcp, "tools/call", new { name = "get_command_context", arguments = new { commandType = "setDhwTemperature" } });
        var commandContext = JsonDocument.Parse(context.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        var preparedCommand = await Rpc(mcp, "tools/call", new { name = "prepare_command", arguments = new { commandType = "setDhwTemperature", desiredValue = 51, idempotencyKey = Guid.NewGuid(), expectedStateRevision = commandContext.GetProperty("expectedStateRevision").GetString() } });
        var commandId = JsonDocument.Parse(preparedCommand.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement.GetProperty("id").GetGuid();
        Assert.Equal(0, host.Sender.Count);
        var commandConfirmation = await Rpc(mcp, "tools/call", new { name = "confirm_command", arguments = new { area = "scalar", id = commandId, confirmed = true } });
        Assert.False(commandConfirmation.GetProperty("result").TryGetProperty("isError", out var commandError) && commandError.GetBoolean());
        Assert.Equal(1, host.Sender.Count);
        var commandReplay = await Rpc(mcp, "tools/call", new { name = "confirm_command", arguments = new { area = "scalar", id = commandId, confirmed = true } });
        Assert.True(commandReplay.GetProperty("result").GetProperty("isError").GetBoolean()); Assert.Equal(1, host.Sender.Count);
        host.Clock.Now += TimeSpan.FromSeconds(10); host.Telemetry.Receive("main/DHW_Target_Temp", "51"); host.Commands.Tick();
        Assert.Equal(CommandState.ObservedMatchingState, host.Commands.Get(commandId).State);
        var prepare = await Rpc(mcp, "tools/call", new { name = "prepare_settings", arguments = new { plantName = "Isolated MCP", retentionDays = 700, revision = 2 } });
        var content = prepare.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
        var draft = JsonDocument.Parse(content).RootElement.GetProperty("id").GetGuid();
        var confirm = await Rpc(mcp, "tools/call", new { name = "confirm_settings", arguments = new { id = draft, confirmed = true } });
        Assert.False(confirm.GetProperty("result").TryGetProperty("isError", out var isError) && isError.GetBoolean());
        Assert.Equal("Isolated MCP", host.Settings.Read().PlantName);
        var replay = await Rpc(mcp, "tools/call", new { name = "confirm_settings", arguments = new { id = draft, confirmed = true } });
        Assert.True(replay.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/v1/settings/mcp", new { enabled = false, allowWrites = true, revision = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mcp.PostAsJsonAsync("/mcp", new { })).StatusCode);
        Assert.True(new AppSettingsStore(Path.Combine(host.DirectoryPath, "settings.json"), 700).Read().McpAllowWrites);
        Assert.False(new AppSettingsStore(Path.Combine(host.DirectoryPath, "settings.json"), 700).Read().McpEnabled);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/v1/settings/mcp", new { enabled = true, allowWrites = true, revision = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync("/api/v1/settings/mcp/clients/test-client/revoke", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await mcp.PostAsJsonAsync("/mcp", new { })).StatusCode);
        token = await Grant(browser);
        mcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var account = host.Users.Find("admin")!;
        host.Users.Update("admin", new("admin", false, "New-Isolated-Password-42", account.Version));
        Assert.Equal(HttpStatusCode.Forbidden, (await mcp.PostAsJsonAsync("/mcp", new { })).StatusCode);
    }

    [Fact]
    public async Task RestartPreservesBothSwitchesClientRegistrationGrantAndSigningKeys()
    {
        await using var host = new Host(); await host.Start();
        using var browser = host.Client(); await Login(browser, "admin");
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/v1/settings/mcp", new { enabled = true, allowWrites = true, revision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync("/api/v1/settings/mcp/clients", new { clientId = "test-client", displayName = "Restart test", redirectUri = "http://127.0.0.1:19999/callback" })).StatusCode);
        var token = await Grant(browser);
        // Emulate a registration saved before resource-indicator support.
        await using (var scope = host.App.Services.CreateAsyncScope())
        {
            var applications = scope.ServiceProvider.GetRequiredService<OpenIddict.Abstractions.IOpenIddictApplicationManager>();
            var application = (await applications.FindByClientIdAsync("test-client"))!;
            var descriptor = new OpenIddict.Abstractions.OpenIddictApplicationDescriptor();
            await applications.PopulateAsync(descriptor, application);
            descriptor.Permissions.Remove(OpenIddict.Abstractions.OpenIddictConstants.Permissions.Prefixes.Resource + new Uri(host.Address, "/mcp").AbsoluteUri);
            await applications.UpdateAsync(application, descriptor);
        }
        await host.App.StopAsync(); await host.App.DisposeAsync(); await host.Start();
        Assert.True(host.Settings.Read().McpEnabled); Assert.True(host.Settings.Read().McpAllowWrites);
        using var mcp = host.Client(); mcp.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var result = await Rpc(mcp, "tools/call", new { name = "get_system", arguments = new { } });
        Assert.False(result.GetProperty("result").TryGetProperty("isError", out var error) && error.GetBoolean());
        await Login(browser, "admin");
        Assert.NotEmpty(await Grant(browser, "cockpit.read offline_access"));
    }

    [Fact]
    public async Task ReaderHasReadParityButCannotWriteEvenWhenBothSwitchesAreOn()
    {
        await using var host = new Host(); await host.Start();
        host.Settings.Save(host.Settings.Read() with { McpEnabled = true, McpAllowWrites = true }, false);
        using var admin = host.Client(); await Login(admin, "admin");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/v1/settings/mcp/clients", new { clientId = "test-client", displayName = "Reader test", redirectUri = "http://127.0.0.1:19999/callback" })).StatusCode);
        using var browser = host.Client(); await Login(browser, "reader");
        var token = await Grant(browser, "cockpit.read");
        using var mcp = host.Client(); mcp.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var list = await Rpc(mcp, "tools/list", new { });
        var names = list.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToArray();
        Assert.Contains("get_settings", names); Assert.DoesNotContain("prepare_command", names); Assert.DoesNotContain("prepare_settings", names);
        foreach (var name in new[] { "get_settings", "get_system", "get_snapshot", "get_storage", "get_curve_context" })
        {
            var result = await Rpc(mcp, "tools/call", new { name, arguments = new { } });
            Assert.False(result.GetProperty("result").TryGetProperty("isError", out var error) && error.GetBoolean(), name);
        }
        var denied = await Rpc(mcp, "tools/call", new { name = "prepare_command", arguments = new { commandType = "setDhwTemperature", desiredValue = 51, expectedStateRevision = "forbidden", idempotencyKey = Guid.NewGuid() } });
        Assert.True(denied.TryGetProperty("error", out _) || denied.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal(0, host.Sender.Count);
        var account = host.Users.Find("reader")!; host.Users.Update("reader", new("reader", true, null, account.Version));
        Assert.Equal(HttpStatusCode.Forbidden, (await mcp.PostAsJsonAsync("/mcp", new { })).StatusCode);
        mcp.DefaultRequestHeaders.Authorization = new("Bearer", "invalid-token");
        var unauthorized = await mcp.PostAsJsonAsync("/mcp", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Contains("resource_metadata", unauthorized.Headers.WwwAuthenticate.ToString());
    }
}
