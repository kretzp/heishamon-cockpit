using System.Text;
using Cockpit.Application;
using ModelContextProtocol;

public static class McpCsvExport
{
    // MCP returns JSON rather than a download. Bound accumulation before the
    // host's final 2 MiB response check, including room for escaping/envelopes.
    public const int MaximumCharacters = 128 * 1024;
    public static async Task<string> ReadAsync(IHistoryStore history, HistoryQuery query, CancellationToken token)
    {
        var csv = new StringBuilder();
        await foreach (var row in history.ExportRowsAsync(query, token))
        {
            if (row.Length > MaximumCharacters - csv.Length)
                throw new McpException("CSV too large for MCP; use the browser download or reduce the query.");
            csv.Append(row);
        }
        return csv.ToString();
    }
}
