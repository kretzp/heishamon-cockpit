using System.Text;
using Cockpit.Application;

public sealed class CsvExportResult(IHistoryStore store, HistoryQuery query) : IResult
{
    public async Task ExecuteAsync(HttpContext context)
    {
        var token = context.RequestAborted;
        await using var rows = store.ExportRowsAsync(query, token).GetAsyncEnumerator(token);
        bool available;
        try { available = await rows.MoveNextAsync(); }
        catch (HistoryRequestException error)
        {
            await Results.Problem(statusCode: 400, title: error.Message,
                extensions: new Dictionary<string, object?> { ["errorCode"] = error.Code, ["traceId"] = context.TraceIdentifier }).ExecuteAsync(context);
            return;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            context.Response.StatusCode = 499;
            return;
        }
        catch (Exception)
        {
            await Results.Problem(statusCode: 503, title: "Gespeicherte Daten derzeit nicht verfügbar.",
                extensions: new Dictionary<string, object?> { ["errorCode"] = "storage_unavailable", ["traceId"] = context.TraceIdentifier }).ExecuteAsync(context);
            return;
        }
        context.Response.ContentType = "text/csv; charset=utf-8";
        context.Response.Headers.ContentDisposition = "attachment; filename=waermepumpe.csv";
        await using var writer = new StreamWriter(context.Response.Body, new UTF8Encoding(false), 65536, leaveOpen: true);
        while (available)
        {
            await writer.WriteAsync(rows.Current.AsMemory(), token);
            available = await rows.MoveNextAsync();
        }
        await writer.FlushAsync(token);
    }
}
