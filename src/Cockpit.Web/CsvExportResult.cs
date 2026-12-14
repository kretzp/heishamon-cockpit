using System.Buffers;
using System.Text;
using Cockpit.Application;

public sealed class CsvExportResult(IHistoryExport store, HistoryQuery query, TimeSpan? maximumDuration = null) : IResult
{
    public async Task ExecuteAsync(HttpContext context)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        deadline.CancelAfter(maximumDuration ?? TimeSpan.FromSeconds(CsvExportPolicy.MaximumSeconds));
        var token = deadline.Token;
        var writing = 0;
        void ClearDownloadHeaders() {
            context.Response.Headers.Remove("Content-Disposition");
            context.Response.ContentType = null;
        }
        using var abort = token.Register(() => { if (Volatile.Read(ref writing) != 0) context.Abort(); });
        try
        {
            await using var rows = store.ExportRowsAsync(query, token).GetAsyncEnumerator(token);
            var available = await rows.MoveNextAsync();
            context.Response.ContentType = "text/csv; charset=utf-8";
            context.Response.Headers.ContentDisposition = "attachment; filename=waermepumpe.csv";
            var buffer = new ArrayBufferWriter<byte>(65536);
            async Task Flush()
            {
                if (buffer.WrittenCount == 0) return;
                Volatile.Write(ref writing, 1);
                await context.Response.Body.WriteAsync(buffer.WrittenMemory, token).AsTask().WaitAsync(token);
                buffer.Clear();
            }
            while (available)
            {
                var bytes = Encoding.UTF8.GetByteCount(rows.Current);
                if (buffer.WrittenCount > 0 && bytes > 65536 - buffer.WrittenCount) await Flush();
                buffer.Advance(Encoding.UTF8.GetBytes(rows.Current, buffer.GetSpan(bytes)));
                if (buffer.WrittenCount >= 65536) await Flush();
                available = await rows.MoveNextAsync();
            }
            await Flush();
            Volatile.Write(ref writing, 1);
            await context.Response.Body.FlushAsync(token).WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (writing != 0 || context.Response.HasStarted) context.Abort();
            else {
                ClearDownloadHeaders();
                context.Response.StatusCode = context.RequestAborted.IsCancellationRequested ? 499 : StatusCodes.Status504GatewayTimeout;
            }
        }
        catch (HistoryRequestException error) when (writing == 0 && !context.Response.HasStarted)
        {
            ClearDownloadHeaders();
            await Results.Problem(statusCode: error.Code == "export_busy" ? 429 : 400, title: error.Message,
                extensions: new Dictionary<string, object?> { ["errorCode"] = error.Code, ["traceId"] = context.TraceIdentifier }).ExecuteAsync(context);
        }
        catch (Exception)
        {
            if (writing != 0 || context.Response.HasStarted) { context.Abort(); return; }
            ClearDownloadHeaders();
            await Results.Problem(statusCode: 503, title: "Gespeicherte Daten derzeit nicht verfügbar.",
                extensions: new Dictionary<string, object?> { ["errorCode"] = "storage_unavailable", ["traceId"] = context.TraceIdentifier }).ExecuteAsync(context);
        }
    }
}
