using Cockpit.Application;
using Cockpit.Infrastructure.Persistence;

public sealed record SettingsInput(string PlantName, int RetentionDays, long Revision, bool ConfirmReduction, AlternativePowerOptions? AlternativePower = null, bool? EnableRelaySwitching = null, double? DailyCompletenessHours = null, int? SampleSeconds = null, int? CsvMaxRows = null);
public static class SettingsEndpoints
{
    public sealed record McpWriteInput(bool Enabled, bool AllowWrites, long Revision);
    public static void MapMcpWriteSettings(this WebApplication app)
    {
        app.MapGet("/api/v1/settings/mcp", (AppSettingsStore settings, IServiceProvider services) =>
            Results.Ok(new { enabled = settings.Read().McpEnabled, allowWrites = settings.Read().McpAllowWrites, revision = settings.Read().Revision,
                endpoint = services.GetService<McpAddress>()?.Resource.AbsoluteUri }));
        app.MapPost("/api/v1/settings/mcp", (McpWriteInput input, AppSettingsStore settings, McpOperationGate gate) => gate.RunAsync(() =>
        {
            var saved = settings.Save(settings.Read() with { McpEnabled = input.Enabled, McpAllowWrites = input.AllowWrites, Revision = input.Revision }, false);
            return Task.FromResult(Results.Ok(new { enabled = saved.McpEnabled, allowWrites = saved.McpAllowWrites, revision = saved.Revision }));
        })).RequireAuthorization("admin").RequireRateLimiting("commands");
    }
    public static void MapSettings(this WebApplication app, bool enabled, HistoryPolicy active, string source)
    {
        app.MapGet("/api/v1/settings", (AppSettingsStore settings) => {
            var values = settings.Read();
            return Results.Ok(new { values, enabled, source, sampleSeconds = active.SampleSeconds,
                activeRetentionDays = active.RetentionDays, restartRequired = values.RetentionDays != active.RetentionDays || (values.SampleSeconds ?? active.SampleSeconds) != active.SampleSeconds });
        });
        if (!enabled) return;
        app.MapPost("/api/v1/settings", async (SettingsInput input, AppSettingsStore settings, ControlSendGate relayPermissionGate) => await relayPermissionGate.RunAsync(() => {
            if (input.RetentionDays < active.RetentionDays && !input.ConfirmReduction)
                throw new Cockpit.Domain.CommandRejected(422, "retention_confirmation_required");
            return Task.FromResult(Results.Ok(settings.Save(new(input.PlantName, input.RetentionDays, input.Revision)
            { CsvMaxRows = input.CsvMaxRows ?? settings.Read().CsvMaxRows, SampleSeconds = input.SampleSeconds ?? settings.Read().SampleSeconds, McpEnabled = settings.Read().McpEnabled, McpAllowWrites = settings.Read().McpAllowWrites, DailyCompletenessHours = input.DailyCompletenessHours ?? settings.Read().DailyCompletenessHours, AlternativePower = input.AlternativePower ?? settings.Read().AlternativePower, EnableRelaySwitching = input.EnableRelaySwitching ?? settings.Read().EnableRelaySwitching, PlantModel = settings.Read().PlantModel }, input.ConfirmReduction)));
        })).RequireAuthorization("admin").RequireRateLimiting("commands");
    }

    public static void MapPlantModelSettings(this WebApplication app, bool authenticationEnabled)
    {
        app.MapGet("/api/v1/settings/plant-model", (AppSettingsStore settings) => {
            var current = settings.Read();
            return Results.Ok(new { configuration = current.PlantModel, revision = current.Revision, editable = authenticationEnabled });
        });
        if (!authenticationEnabled) return;
        app.MapPost("/api/v1/settings/plant-model", (PlantModelInput input, AppSettingsStore settings) => {
            if (input.Configuration is null) throw new Cockpit.Domain.CommandRejected(422, "invalid_plant_model");
            var current = settings.Read();
            if (input.Revision != current.Revision) throw new Cockpit.Domain.CommandRejected(409, "settings_conflict");
            var saved = settings.Save(current with { PlantModel = input.Configuration, Revision = input.Revision }, false);
            return Results.Ok(new { configuration = saved.PlantModel, revision = saved.Revision, editable = true });
        }).RequireAuthorization("admin").RequireRateLimiting("commands");
    }
}

public sealed record PlantModelInput(PlantModelOptions? Configuration, long Revision);
