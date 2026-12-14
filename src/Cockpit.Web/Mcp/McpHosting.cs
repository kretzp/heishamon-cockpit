using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Cockpit.Application;
using Cockpit.Domain;
using Cockpit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenIddict.Validation.AspNetCore;

public sealed class McpOAuthDb(DbContextOptions<McpOAuthDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder builder) { base.OnModelCreating(builder); builder.UseOpenIddict(); }
}

public sealed record McpAddress(Uri Origin)
{
    public Uri Resource => new(Origin, "/mcp");
}

public static class McpHosting
{
    public static void AddCockpitMcp(this IServiceCollection services, string dataDirectory, Uri origin, bool allowLoopbackHttp)
    {
        if (origin.AbsolutePath != "/" || !string.IsNullOrEmpty(origin.Query) || !string.IsNullOrEmpty(origin.Fragment) || !string.IsNullOrEmpty(origin.UserInfo)
            || origin.Scheme != "https" && !(allowLoopbackHttp && origin.Scheme == "http" && origin.IsLoopback))
            throw new ArgumentException("Mcp:PublicUrl must be an HTTPS origin (HTTP only for isolated loopback).");
        services.AddSingleton(new McpAddress(origin));
        services.AddHttpContextAccessor();
        services.AddSingleton(sp => new McpDrafts(sp.GetService<TimeProvider>(),
            sp.GetRequiredService<IConfiguration>().GetValue<bool>("Mcp:RequireBrowserApproval")));
        services.AddSingleton<IAuthorizationHandler, McpPermissionHandler>();
        services.AddAuthorization(options => {
            foreach (var (name, scope, write) in new[] { ("read", "cockpit.read", false), ("control", "cockpit.control", true), ("settings", "cockpit.settings", true) })
                options.AddPolicy("mcp." + name, policy => policy.AddAuthenticationSchemes(McpAuthenticationDefaults.AuthenticationScheme)
                    .RequireAuthenticatedUser().AddRequirements(new McpPermission(scope, write)));
        });
        services.AddDbContext<McpOAuthDb>(options => { options.UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder {
            DataSource = Path.Combine(dataDirectory, "mcp-oauth.db") }.ToString()); options.UseOpenIddict(); });
        var certificate = LoadCertificate(Path.Combine(dataDirectory, "auth-keys", "mcp-oauth.pfx"));
        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<McpOAuthDb>())
            .AddServer(options => {
                options.SetIssuer(origin);
                options.SetAuthorizationEndpointUris("/connect/authorize").SetTokenEndpointUris("/connect/token");
                options.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow().RequireProofKeyForCodeExchange();
                options.RegisterScopes("cockpit.read", "cockpit.control", "cockpit.settings");
                options.RegisterResources(new Uri(origin, "/mcp").AbsoluteUri);
                options.SetAccessTokenLifetime(TimeSpan.FromMinutes(5)).SetRefreshTokenLifetime(TimeSpan.FromDays(30));
                options.AddSigningCertificate(certificate).AddEncryptionCertificate(certificate);
                var integration = options.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough();
                if (allowLoopbackHttp && origin.Scheme == "http") integration.DisableTransportSecurityRequirement();
            })
            .AddValidation(options => {
                options.UseLocalServer(); options.AddAudiences(new Uri(origin, "/mcp").AbsoluteUri);
                options.EnableAuthorizationEntryValidation(); options.EnableTokenEntryValidation(); options.UseAspNetCore();
            });
        services.AddAuthentication().AddMcp(options => {
            options.ForwardAuthenticate = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
            options.ResourceMetadata = new() { Resource = new Uri(origin, "/mcp").AbsoluteUri, AuthorizationServers = [origin.AbsoluteUri],
                ScopesSupported = ["cockpit.read", "cockpit.control", "cockpit.settings"] };
        });
        services.AddMcpServer().WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<McpTools>().AddAuthorizationFilters().WithRequestFilters(filters => {
                filters.AddCallToolFilter(next => async (context, token) => await context.Services!.GetRequiredService<McpOperationGate>().RunAsync(async () => {
                    var user = context.Services!.GetRequiredService<IHttpContextAccessor>().HttpContext!.User;
                    var name = context.Params?.Name ?? "";
                    var write = name.StartsWith("prepare_", StringComparison.Ordinal) || name.StartsWith("confirm_", StringComparison.Ordinal) || name == "cancel_command";
                    var policy = write && name.EndsWith("_settings", StringComparison.Ordinal) ? "mcp.settings" : write ? "mcp.control" : "mcp.read";
                    if (!(await context.Services!.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, policy)).Succeeded)
                        throw new McpException("Access denied.");
                    using var lease = write ? context.Services!.GetRequiredService<CockpitWriteLimiter>().Limiter.AttemptAcquire() : null;
                    if (lease is { IsAcquired: false }) throw new McpException("Rate limit exceeded.");
                    try
                    {
                        var result = await next(context, token);
                        if (JsonSerializer.SerializeToUtf8Bytes(result).Length > 2 * 1024 * 1024) throw new McpException("Response too large; reduce the query.");
                        return result;
                    }
                    catch (CommandRejected error) { throw new McpException(error.Code); }
                    catch (HistoryRequestException error) { throw new McpException(error.Code); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (McpException) { throw; }
                    catch (Exception) { throw new McpException("Operation failed; read status before any further write. No automatic retry."); }
                }, token));
            });
    }

    public static async Task InitializeCockpitMcpAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<McpOAuthDb>();
        var databasePath = database.Database.GetDbConnection().DataSource;
        if (!OperatingSystem.IsWindows())
        {
            try { using var file = new FileStream(databasePath, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }); }
            catch (IOException) when (File.Exists(databasePath)) { }
            var mode = File.GetUnixFileMode(databasePath);
            if ((mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                throw new InvalidOperationException("The MCP OAuth database must be accessible only to its owner.");
        }
        await database.Database.EnsureCreatedAsync();
        // Existing Cockpit registrations already target this server. Preserve their
        // scopes/grants while allowing clients to send its RFC 8707 resource indicator.
        var applications = scope.ServiceProvider.GetRequiredService<OpenIddict.Abstractions.IOpenIddictApplicationManager>();
        var resourcePermission = OpenIddict.Abstractions.OpenIddictConstants.Permissions.Prefixes.Resource
            + app.Services.GetRequiredService<McpAddress>().Resource.AbsoluteUri;
        await foreach (var application in applications.ListAsync())
        {
            if (await applications.HasPermissionAsync(application, resourcePermission)) continue;
            var descriptor = new OpenIddict.Abstractions.OpenIddictApplicationDescriptor();
            await applications.PopulateAsync(descriptor, application);
            descriptor.Permissions.Add(resourcePermission);
            await applications.UpdateAsync(application, descriptor);
        }
        var settings = app.Services.GetRequiredService<AppSettingsStore>();
        var drafts = app.Services.GetRequiredService<McpDrafts>();
        settings.Changed += _ => drafts.Clear();
    }

    // Install before authentication handlers, including their discovery endpoints.
    public static void UseCockpitMcpGate(this WebApplication app, bool requireHttps)
    {
        app.Use(async (context, next) => {
            var path = context.Request.Path;
            if (path.StartsWithSegments("/mcp") || path.StartsWithSegments("/connect") || path.StartsWithSegments("/.well-known"))
            {
                context.Response.Headers.CacheControl = "no-store";
                var address = context.RequestServices.GetRequiredService<McpAddress>();
                if (!context.RequestServices.GetRequiredService<AppSettingsStore>().Read().McpEnabled)
                { context.Response.StatusCode = 404; return; }
                if (requireHttps && !context.Request.IsHttps || context.Request.Host != new HostString(address.Origin.Authority)
                    || context.Request.Headers.Origin.Count > 0 && context.Request.Headers.Origin.ToString() != address.Origin.GetLeftPart(UriPartial.Authority))
                { context.Response.StatusCode = 403; return; }
            }
            await next(context);
        });
    }

    public static void MapCockpitMcp(this WebApplication app)
    {
        app.MapMcp("/mcp").RequireAuthorization("mcp.read").RequireRateLimiting("mcp");
        app.MapMcpOAuth();
        if (app.Configuration.GetValue<bool>("Mcp:RequireBrowserApproval")) app.MapDraftApproval();
    }

    private static X509Certificate2 LoadCertificate(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            using var key = RSA.Create(3072);
            var request = new CertificateRequest("CN=Cockpit MCP OAuth", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
            var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using var file = new FileStream(path, fileOptions);
            file.Write(certificate.Export(X509ContentType.Pfx)); file.Flush(true);
        }
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite)) != 0)
            throw new InvalidOperationException("The MCP OAuth key must be accessible only to its owner.");
        return X509CertificateLoader.LoadPkcs12FromFile(path, "", X509KeyStorageFlags.EphemeralKeySet);
    }
}
