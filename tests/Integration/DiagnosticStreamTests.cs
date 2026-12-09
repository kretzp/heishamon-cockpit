using System.Text.Json;
using Cockpit.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Cockpit.Integration;
public sealed class DiagnosticStreamTests
{
    private sealed class Lifetime : IHostApplicationLifetime {
        public CancellationToken ApplicationStarted => default;
        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        public void StopApplication() { }
    }
    private static DefaultHttpContext Context(CancellationToken token = default) {
        var services = new ServiceCollection().AddSingleton<IHostApplicationLifetime>(new Lifetime()).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services, RequestAborted = token };
        context.Response.Body = new MemoryStream(); return context;
    }
    private sealed class ProgressStream(ManualResetEventSlim delivered) : MemoryStream
    {
        public override Task FlushAsync(CancellationToken token) {
            if (System.Text.Encoding.UTF8.GetString(ToArray()).Contains("processing")) delivered.Set();
            return base.FlushAsync(token);
        }
    }
    [Fact]
    public async Task SynchronousProducerFlushesProgressBeforeItCompletes() {
        using var delivered = new ManualResetEventSlim(); var context = Context();
        context.Response.Body = new ProgressStream(delivered);
        await new DiagnosticStreamResult((progress, _) => {
            progress.Report(new(5, 90, "processing"));
            Assert.True(delivered.Wait(TimeSpan.FromSeconds(5)), "Progress must flush while calculation is still running.");
            return Task.FromResult<object>(new { complete = true });
        }).ExecuteAsync(context);
        Assert.True(delivered.IsSet);
        Assert.Contains("result", System.Text.Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()));
    }

    [Fact]
    public async Task StreamsProgressThenOneFinalResultAndSanitizesFailures() {
        var context = Context();
        await new DiagnosticStreamResult(async (progress, token) => {
            progress.Report(new(5, 90, "processing")); await Task.Delay(5, token);
            return new { heat = 123d };
        }).ExecuteAsync(context);
        var text = System.Text.Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        var frames = text.Trim().Split('\n').Select(x => JsonDocument.Parse(x)).ToArray();
        Assert.Equal("application/x-ndjson", context.Response.ContentType);
        Assert.Equal("progress", frames[0].RootElement.GetProperty("type").GetString());
        Assert.Equal("result", frames[^1].RootElement.GetProperty("type").GetString());
        Assert.Equal(123, frames[^1].RootElement.GetProperty("result").GetProperty("heat").GetDouble());
        var failed = Context();
        await new DiagnosticStreamResult((_, _) => throw new Exception("secret SQL details")).ExecuteAsync(failed);
        var error = System.Text.Encoding.UTF8.GetString(((MemoryStream)failed.Response.Body).ToArray());
        Assert.Contains("storage_unavailable", error); Assert.DoesNotContain("secret", error); Assert.DoesNotContain("\"result\"", error);
    }
    [Fact]
    public async Task ClosingTheRequestCancelsAndAwaitsOwnedWork() {
        using var cancel = new CancellationTokenSource(); var context = Context(cancel.Token); var stopped = false;
        await new DiagnosticStreamResult(async (_, token) => {
            try { cancel.Cancel(); await Task.Delay(Timeout.Infinite, token); return new object(); }
            finally { stopped = true; }
        }).ExecuteAsync(context);
        Assert.True(stopped);
        var text = System.Text.Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        Assert.DoesNotContain("\"result\"", text);
    }
}
