using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cockpit.Infrastructure.Persistence;

public sealed partial class SqliteHistoryStore
{
    // The preserved import table is the durable evidence, not a disposable
    // cache. No numeric range or similarity of powers proves provenance.
    private sealed class LegacyEfficiencySources
    {
        private sealed record Slot(string Generation, EfficiencyProfile Profile, long Received, double? Primary, double? Auxiliary);
        private readonly Dictionary<long, Slot> slots = [];
        private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        private static string Generation(string value)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
            long number = 0;
            foreach (var b in bytes.Take(6)) number = (number << 8) | b;
            return ((1L << 50) + number).ToString(CultureInfo.InvariantCulture);
        }
        private static readonly string MissingFrame = Generation("missing-frame");
        public static async Task<LegacyEfficiencySources?> Load(HistoryDb db, long from, long to, CancellationToken token)
        {
            await db.Database.OpenConnectionAsync(token);
            using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ShellySamples'";
            if (Convert.ToInt64(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) == 0) return null;
            command.CommandText = """
                SELECT Time,Generation,DeviceId,Heater,HeaterReceived,Heatpump,HeatpumpReceived FROM (
                    SELECT *, ROW_NUMBER() OVER(PARTITION BY Time/30000 ORDER BY Time DESC,Id DESC) AS SlotRank
                    FROM ShellySamples WHERE Time >= $from AND Time < $to
                ) WHERE SlotRank=1 ORDER BY Time
                """;
            var first = command.CreateParameter(); first.ParameterName = "$from"; first.Value = from / 30 * 30000; command.Parameters.Add(first);
            var last = command.CreateParameter(); last.ParameterName = "$to"; last.Value = (to / 30 + 1) * 30000; command.Parameters.Add(last);
            var result = new LegacyEfficiencySources();
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                token.ThrowIfCancellationRequested();
                if (result.slots.Count >= 100_000)
                    throw new HistoryRequestException("too_many_source_frames", "Herkunftsprüfung überschreitet das Ressourcenbudget. Keine vollständige Auswertung; Zeitraum verkürzen.");
                if (reader.IsDBNull(1) || reader.IsDBNull(2)) continue;
                var time = reader.GetInt64(0); var epoch = reader.GetString(1); var device = reader.GetString(2);
                if (string.IsNullOrWhiteSpace(device) || !Guid.TryParse(epoch, out _)) continue;
                double? Recorded(int value, int received) => !reader.IsDBNull(value) && !reader.IsDBNull(received)
                    && reader.GetDouble(value) is var watts && double.IsFinite(watts) && watts >= 0
                    && time - reader.GetInt64(received) is >= 0 and <= 120000 ? watts : null;
                // This exact C/A mapping is the historical import contract.
                // Matching both migrated channels and their marker timestamp is
                // required before applying it to any observation.
                var profile = new EfficiencyProfile("legacy-shelly-ca-" + Hash(device), "shelly-import-slot-v1", "C:heatpump;A:internal-heater;W;scale=1");
                result.slots.Add(time / 30000 * 30, new(Generation(device + ":" + epoch), profile, time, Recorded(3, 4), Recorded(5, 6)));
            }
            return result;
        }
        public EfficiencyObservation Resolve(EfficiencyObservation observation, PowerFrame frame)
        {
            if (observation.ElectricalSource != "alternative-mqtt") return observation;
            if (!slots.TryGetValue(frame.Time, out var slot))
                return observation.Generation == MissingFrame && observation.ElectricalWatts is null && observation.AuxiliaryWatts is null
                    ? observation with { MissingSourceFrame = true } : observation;
            return observation.Generation == slot.Generation && frame.Received[13] == slot.Received && frame.Received[14] == slot.Received
                && observation.ElectricalWatts == slot.Primary && observation.AuxiliaryWatts == slot.Auxiliary
                ? observation with { Profile = slot.Profile } : observation;
        }
    }
}
