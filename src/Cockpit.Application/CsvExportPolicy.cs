namespace Cockpit.Application;

public static class CsvExportPolicy
{
    public const int MaximumSeconds = 120;
    public const int DefaultRows = 100_000;
    public const int MinimumRows = 1_000;
    public const int MaximumRows = 100_000_000;
    public static bool IsValid(int rows) => rows is >= MinimumRows and <= MaximumRows;
}
