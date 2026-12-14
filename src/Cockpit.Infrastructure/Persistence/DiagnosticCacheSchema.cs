using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cockpit.Infrastructure.Persistence;

// Revision tombstones live with the dataset, so an atomic whole-file import
// replaces data, identity, revisions and cached entries together.
internal static class DiagnosticCacheSchema
{
    internal const string Version = "diagnostic-days-v2;normalization-v2;source-slot-v1;flow-v1";
    internal const string Tables = """
        CREATE TABLE DiagnosticDataset (Id INTEGER PRIMARY KEY CHECK(Id=1), Identity TEXT NOT NULL);
        INSERT INTO DiagnosticDataset VALUES(1,lower(hex(randomblob(16))));
        CREATE TABLE DiagnosticRevisions (Kind INTEGER NOT NULL, Time INTEGER NOT NULL, Token TEXT NOT NULL, PRIMARY KEY(Kind,Time)) WITHOUT ROWID;
        CREATE TABLE DiagnosticDays (Date TEXT NOT NULL, Kind TEXT NOT NULL, Stamp TEXT NOT NULL, Payload TEXT NOT NULL, Hash TEXT NOT NULL, PRIMARY KEY(Date,Kind)) WITHOUT ROWID;
        """;
    private const string Keys = "'heatPowerConsumption','coolPowerConsumption','dhwPowerConsumption','heatPowerProduction','dhwPowerProduction','heatpumpState','compressorFrequency','defrostState','internalHeaterState','operatingMode','threeWayValveState','alternativeHeatpumpPower','alternativeHeaterPower','alternativePowerEnabled','alternativePowerGeneration','dhwTemperature','sterilizationState','outsideTemperature','flowTemperature','mainTargetTemperature'";
    internal static IReadOnlyDictionary<string, string> Triggers(bool legacy)
    {
        var result = new Dictionary<string, string>();
        void Add(string table, int kind, string expression, string? when = null)
        {
            foreach (var operation in new[] { "INSERT", "UPDATE", "DELETE" }) {
                var name = "DiagnosticRevision_" + table + "_" + operation;
                string Mark(string prefix) => $"INSERT INTO DiagnosticRevisions(Kind,Time,Token) VALUES({kind},{expression.Replace("$row", prefix)},lower(hex(randomblob(16)))) ON CONFLICT(Kind,Time) DO UPDATE SET Token=excluded.Token;";
                var prefixes = operation == "INSERT" ? new[] { "NEW" } : operation == "DELETE" ? ["OLD"] : ["OLD", "NEW"];
                var predicate = when is null ? "" : " WHEN " + string.Join(" OR ", prefixes.Select(p => when.Replace("$row", p)));
                result.Add(name, $"""CREATE TRIGGER IF NOT EXISTS "{name}" AFTER {operation} ON "{table}"{predicate} BEGIN {string.Join(' ', prefixes.Select(Mark))} END""");
            }
        }
        Add("Samples", 1, "$row.Time", "$row.Key IN (" + Keys + ")");
        Add("SamplingPeriods", 3, "0");
        Add("Metadata", 3, "0");
        if (legacy) Add("ShellySamples", 2, "CAST($row.Time/1000 AS INTEGER)");
        // Keep one token per UTC hour. Reading every sample revision for a
        // cached year would otherwise scan millions of rows on each request.
        foreach (var operation in new[] { "INSERT", "UPDATE" })
        {
            var name = "DiagnosticRevision_Energy_" + operation;
            result.Add(name, $"""
                CREATE TRIGGER IF NOT EXISTS "{name}" AFTER {operation} ON DiagnosticRevisions
                WHEN NEW.Kind IN (1,2) BEGIN
                    INSERT INTO DiagnosticRevisions(Kind,Time,Token)
                    VALUES(5, NEW.Time / 3600, NEW.Token)
                    ON CONFLICT(Kind,Time) DO UPDATE SET Token=excluded.Token;
                END
                """);
        }
        return result;
    }
    internal static async Task InstallLegacyTracking(HistoryDb db, CancellationToken token)
    {
        var legacy = await HasLegacy(db, token);
        foreach (var sql in Triggers(legacy).Values) await db.Database.ExecuteSqlRawAsync(sql, token);
    }
    internal static async Task<bool> HasLegacy(HistoryDb db, CancellationToken token)
    {
        await db.Database.OpenConnectionAsync(token);
        using var c = db.Database.GetDbConnection().CreateCommand(); c.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        c.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ShellySamples'";
        return Convert.ToInt32(await c.ExecuteScalarAsync(token)) == 1;
    }
    internal static async Task<bool> Valid(HistoryDb db, CancellationToken token)
    {
        await db.Database.OpenConnectionAsync(token);
        using var c = db.Database.GetDbConnection().CreateCommand(); c.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        c.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('DiagnosticDataset','DiagnosticDays','DiagnosticRevisions')";
        if (Convert.ToInt32(await c.ExecuteScalarAsync(token)) != 3) return false;
        var expected = Triggers(await HasLegacy(db, token));
        c.CommandText = "SELECT name,sql FROM sqlite_master WHERE type='trigger' AND name LIKE 'DiagnosticRevision_%'";
        static string Normalize(string s) => string.Concat(s.Replace("IF NOT EXISTS ", "", StringComparison.OrdinalIgnoreCase).Where(c => !char.IsWhiteSpace(c))).TrimEnd(';');
        var found = new Dictionary<string, string>();
        await using var r = await c.ExecuteReaderAsync(token);
        while (await r.ReadAsync(token)) found.Add(r.GetString(0), r.GetString(1));
        return expected.All(x => found.TryGetValue(x.Key, out var sql) && Normalize(x.Value) == Normalize(sql));
    }
}
