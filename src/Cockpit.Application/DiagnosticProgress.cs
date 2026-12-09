namespace Cockpit.Application;

// Completed units are Berlin day fragments, not measured-data coverage.
public sealed record DiagnosticProgress(int CompletedDays, int TotalDays, string Stage);
