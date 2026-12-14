using System.Globalization;
using Cockpit.Application;

public static class HistoryEndpoints
{
    public static IResult Readiness(StorageStatus status) => status.State == "ready"
        ? Results.Ok(new { status = "ready" })
        : Results.Json(new { status = "not-ready" }, statusCode: 503);

    public static void MapHistory(this WebApplication app)
    {
        app.MapGet("/api/v1/diagnostics/efficiency/stream", (HttpContext context, IHistoryStore store, HistoryWorker recorder, IConfiguration configuration) =>
            Stream(context, recorder, async (progress, token) => await store.DiagnosticEfficiencyAsync(
                Date(context, "from"), Date(context, "to"),
                new(configuration.GetValue<double?>("Analysis:MinimumElectricalKwh") ?? .5), token, progress)));
        app.MapGet("/api/v1/diagnostics/outdoor-efficiency/stream", (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            Stream(context, recorder, async (progress, token) => await store.OutdoorEfficiencyAsync(
                CalendarDate(context, "from"), CalendarDate(context, "to"), token, progress)));
        app.MapGet("/api/v1/diagnostics/outdoor-comparison/stream", (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            Stream(context, recorder, async (progress, token) => await store.OutdoorComparisonAsync(
                CalendarDate(context, "fromA"), CalendarDate(context, "toA"),
                CalendarDate(context, "fromB"), CalendarDate(context, "toB"), token, progress)));
        app.MapGet("/api/v1/diagnostics/outdoor-comparison", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, async () => {
                try { return Results.Ok(await store.OutdoorComparisonAsync(CalendarDate(context, "fromA"), CalendarDate(context, "toA"),
                    CalendarDate(context, "fromB"), CalendarDate(context, "toB"), context.RequestAborted)); }
                catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested) {
                    return Results.Problem(statusCode: 503, title: "Vergleich benötigt zu lange. Bitte Zeiträume verkürzen.",
                        extensions: new Dictionary<string, object?> { ["errorCode"] = "outdoor_comparison_timeout" });
                }
            }));
        app.MapGet("/api/v1/diagnostics/outdoor-efficiency", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, async () => {
                try { return Results.Ok(await store.OutdoorEfficiencyAsync(CalendarDate(context, "from"), CalendarDate(context, "to"), context.RequestAborted)); }
                catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested) {
                    return Results.Problem(statusCode: 503, title: "Temperaturprofil benötigt zu lange. Bitte Zeitraum verkürzen.",
                        extensions: new Dictionary<string, object?> { ["errorCode"] = "outdoor_analysis_timeout" });
                }
            }));
        app.MapGet("/api/v1/storage", (HistoryWorker recorder) => recorder.Status);
        app.MapGet("/api/v1/diagnostics/heaters", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, async () => Results.Ok(await store.HeaterChecksAsync(Date(context, "to"), context.RequestAborted))));
        app.MapGet("/api/v1/diagnostics/findings", async (HttpContext context, IHistoryStore store, HistoryWorker recorder, IConfiguration configuration) =>
            await Handle(context, recorder, async () => Results.Ok(await store.PlantCheckAsync(
                Date(context, "from"), Date(context, "to"),
                new PeriodEfficiencyPolicy(configuration.GetValue<double?>("Analysis:MinimumElectricalKwh") ?? 0.5),
                context.RequestAborted))));
        app.MapGet("/api/v1/diagnostics/dhw", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, async () => Results.Ok(await store.DhwChargesAsync(
                Date(context, "from"), Date(context, "to"), context.RequestAborted))));
        app.MapGet("/api/v1/diagnostics/efficiency", async (HttpContext context, IHistoryStore store, HistoryWorker recorder, IConfiguration configuration) =>
            await Handle(context, recorder, async () => Results.Ok(await store.DiagnosticEfficiencyAsync(
                Date(context, "from"), Date(context, "to"),
                new PeriodEfficiencyPolicy(configuration.GetValue<double?>("Analysis:MinimumElectricalKwh") ?? 0.5),
                context.RequestAborted))));
        app.MapGet("/api/v1/diagnostics/cycles", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, async () => {
                var minimum = 10;
                if (context.Request.Query.TryGetValue("minimumRunMinutes", out var value)
                    && !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out minimum))
                    throw new HistoryRequestException("invalid_minimum_run", "Die Mindestlaufzeit muss zwischen 1 und 60 Minuten liegen.");
                return Results.Ok(await store.CyclesAsync(Date(context, "from"), Date(context, "to"),
                    context.RequestAborted, minimum));
            }));
        app.MapGet("/api/v1/history/cop", async (HttpContext context, IHistoryStore store, HistoryWorker recorder, IConfiguration configuration) =>
            await Handle(context, recorder, async () => {
                var window = context.Request.Query["windowMinutes"].ToString();
                if (!int.TryParse(window, out var minutes)) throw new HistoryRequestException("invalid_window", "Fenster muss 5, 15 oder 30 Minuten sein.");
                var policy = new CopPolicy(configuration.GetValue<double?>("Analysis:MinimumElectricalWatts") ?? 200,
                    CopPolicy.PairSeconds);
                return Results.Ok(await store.CopAsync(Parse(context, store), minutes, policy, context.RequestAborted));
            }));
        app.MapGet("/api/v1/history/energy", async (HttpContext context, IHistoryStore store, HistoryWorker recorder, IConfiguration configuration) =>
            await Handle(context, recorder, async () => {
                if (!int.TryParse(context.Request.Query["year"], out var year)) throw new HistoryRequestException("invalid_year", "Ungültiges Kalenderjahr.");
                var result = await store.EnergyAsync(year, configuration.GetValue<int?>("Telemetry:MaxPairSeconds") ?? 10,
                    DateTimeOffset.UtcNow, context.RequestAborted);
                var hours = context.RequestServices.GetService<Cockpit.Infrastructure.Persistence.AppSettingsStore>()?.Read().DailyCompletenessHours ?? 20;
                return Results.Ok(result.WithCompletenessHours(hours));
            }));
        app.MapGet("/api/v1/history", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, async () => Results.Ok(await store.QueryAsync(Parse(context, store), context.RequestAborted))));
        app.MapGet("/api/v1/history/pairs", async (HttpContext context, IHistoryStore store, HistoryWorker recorder, IConfiguration configuration) =>
            await Handle(context, recorder, async () => Results.Ok(await store.PairsAsync(Parse(context, store),
                configuration.GetValue<int?>("Telemetry:MaxPairSeconds") ?? 10, context.RequestAborted))));
        app.MapGet("/api/v1/history/intervals", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, async () => Results.Ok(await store.IntervalsAsync(Parse(context, store), context.RequestAborted))));
        app.MapGet("/api/v1/events", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, async () =>
            {
                var value = context.Request.Query["cursor"].ToString();
                long? cursor = string.IsNullOrEmpty(value) ? null : long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id
                    : throw new HistoryRequestException("invalid_cursor", "Ungültiger Cursor.");
                var kind = context.Request.Query["kind"].ToString();
                return Results.Ok(await store.EventsAsync(cursor, string.IsNullOrEmpty(kind) ? null : kind, context.RequestAborted));
            }));
        app.MapGet("/api/v1/export.csv", async (HttpContext context, IHistoryStore store, HistoryWorker recorder) =>
            await Handle(context, recorder, () => Task.FromResult<IResult>(new CsvExportResult(store, Parse(context, store)))));
    }
    private static IResult Stream(HttpContext context, HistoryWorker recorder,
        Func<IProgress<DiagnosticProgress>, CancellationToken, Task<object>> calculate) => recorder.Status.State != "ready"
        ? Results.Problem(statusCode: 503, title: "Aufzeichnung nicht verfügbar.",
            extensions: new Dictionary<string, object?> { ["errorCode"] = "storage_unavailable", ["traceId"] = context.TraceIdentifier })
        : new DiagnosticStreamResult(calculate);

    private static HistoryQuery Parse(HttpContext context, IHistoryStore store)
    {
        var input = context.Request.Query;
        var bucketText = input["bucketSeconds"].ToString();
        var from = Date(context, "from"); var to = Date(context, "to");
        var grid = new SamplingTimeline(store.SamplingPeriods).GridSeconds(from, to);
        int bucket = string.IsNullOrEmpty(bucketText) ? grid : int.TryParse(bucketText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed
            : throw new HistoryRequestException("invalid_bucket", "Ungültiges Zeitraster.");
        return new(input["keys"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries), from, to, bucket);
    }
    private static DateOnly CalendarDate(HttpContext context, string name)
    {
        if (!DateOnly.TryParseExact(context.Request.Query[name], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new HistoryRequestException("invalid_outdoor_range", "Temperaturprofil: vollständige Kalendertage als JJJJ-MM-TT erforderlich.");
        return date;
    }
    private static DateTimeOffset Date(HttpContext context, string name)
    {
        var text = context.Request.Query[name].ToString();
        if (!text.Contains('T') || !(text.EndsWith('Z') || System.Text.RegularExpressions.Regex.IsMatch(text, @"[+-]\d{2}:\d{2}$"))
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new HistoryRequestException("invalid_time", "Zeitpunkte müssen ISO-8601 mit Zeitzone enthalten.");
        return time;
    }
    private static async Task<IResult> Handle(HttpContext context, HistoryWorker recorder, Func<Task<IResult>> action)
    {
        IResult Problem(int status, string code, string message) => Results.Problem(statusCode: status, title: message,
            extensions: new Dictionary<string, object?> { ["errorCode"] = code, ["traceId"] = context.TraceIdentifier });
        if (recorder.Status.State != "ready") return Problem(503, "storage_unavailable", "Aufzeichnung nicht verfügbar; Livewerte bleiben lesbar.");
        try { return await action(); }
        catch (Cockpit.Domain.EfficiencyResourceLimitException) { return Problem(503, "efficiency_resource_limit", "Keine vollständige Auswertung: Ressourcenbudget für Messkonfigurationen überschritten. Zeitraum verkürzen."); }
        catch (HistoryRequestException e) { return Problem(400, e.Code, e.Message); }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { return Results.StatusCode(499); }
        catch (Exception error)
        {
            context.RequestServices.GetService<ILogger<HistoryWorker>>()?.LogError(
                "History query failed ({FailureType}), trace {TraceId}", error.GetType().Name, context.TraceIdentifier);
            return Problem(503, "storage_unavailable", "Gespeicherte Daten derzeit nicht verfügbar.");
        }
    }
}
