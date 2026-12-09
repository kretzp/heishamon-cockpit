using System.Text.Json;
using System.Threading.Channels;
using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.AspNetCore.Http.Features;

// Request-owned work: closing the fetch cancels the same database calculation.
public sealed class DiagnosticStreamResult(Func<IProgress<DiagnosticProgress>, CancellationToken, Task<object>> calculate) : IResult
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed class Sink(ChannelWriter<DiagnosticProgress> writer) : IProgress<DiagnosticProgress>
    {
        public void Report(DiagnosticProgress value) => writer.TryWrite(value);
    }
    public async Task ExecuteAsync(HttpContext context)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,
            context.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
        stop.CancelAfter(TimeSpan.FromSeconds(125));
        var token = stop.Token;
        context.Response.ContentType = "application/x-ndjson";
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Accel-Buffering"] = "no";
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        var updates = Channel.CreateBounded<DiagnosticProgress>(new BoundedChannelOptions(1) {
            FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });
        async Task<object> Run() {
            try { return await calculate(new Sink(updates.Writer), token); }
            finally { updates.Writer.TryComplete(); }
        }
        async Task Send(object value) {
            await context.Response.WriteAsync(JsonSerializer.Serialize(value, Json) + "\n", token);
            await context.Response.Body.FlushAsync(token);
        }
        Task<object>? work = null;
        try {
            await Send(new { type = "progress", progress = new DiagnosticProgress(0, 0, "waiting") });
            work = Task.Run(Run, token);
            await foreach (var progress in updates.Reader.ReadAllAsync(token))
                await Send(new { type = "progress", progress });
            var result = await work;
            token.ThrowIfCancellationRequested();
            await Send(new { type = "result", result });
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (IOException) { stop.Cancel(); }
        catch (Exception error) {
            var code = error switch {
                HistoryRequestException request => request.Code,
                EfficiencyResourceLimitException => "efficiency_resource_limit",
                OperationCanceledException => "diagnostic_timeout",
                _ => "storage_unavailable"
            };
            // No exception text or SQL details cross the API boundary.
            if (!context.RequestAborted.IsCancellationRequested) {
                try {
                    var message = JsonSerializer.Serialize(new { type = "error", errorCode = code }, Json) + "\n";
                    await context.Response.WriteAsync(message, context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                }
                catch (Exception) when (context.RequestAborted.IsCancellationRequested) { }
            }
        }
        finally {
            stop.Cancel();
            if (work is not null) {
                try { await work; } catch (Exception) { /* Observe failed or cancelled request work. */ }
            }
        }
    }
}
