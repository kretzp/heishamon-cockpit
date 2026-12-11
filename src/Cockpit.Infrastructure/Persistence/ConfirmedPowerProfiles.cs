using System.Globalization;
using Cockpit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cockpit.Infrastructure.Persistence;

// Dataset-local, operator-confirmed equivalence. Generations remain acquisition
// sessions; neither equal powers nor installation-local counters prove identity.
internal static class ConfirmedPowerProfiles
{
    internal const string Schema = """
        CREATE TABLE ConfirmedPowerProfiles (
            Generation TEXT NOT NULL,
            FromTime INTEGER NOT NULL CHECK(FromTime >= 0),
            ToTime INTEGER NOT NULL CHECK(ToTime > FromTime),
            ProfileId TEXT NOT NULL CHECK(length(ProfileId) BETWEEN 1 AND 160),
            Channels TEXT NOT NULL CHECK(length(Channels) BETWEEN 1 AND 500),
            PRIMARY KEY(Generation, FromTime)
        );
        """;
    internal sealed record Binding(string Generation, long From, long To, EfficiencyProfile Profile);

    internal static async Task<Binding[]> Load(HistoryDb db, CancellationToken token)
    {
        await db.Database.OpenConnectionAsync(token);
        using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='ConfirmedPowerProfiles')";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) == 0) return [];
        command.CommandText = "SELECT Generation,FromTime,ToTime,ProfileId,Channels FROM ConfirmedPowerProfiles ORDER BY Generation,FromTime LIMIT 1025";
        var result = new List<Binding>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) {
            if (result.Count == 1024) throw new InvalidDataException("Too many confirmed power profiles.");
            var binding = new Binding(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2),
                new("operator-confirmed:" + reader.GetString(3), "operator-confirmed-v1", reader.GetString(4)));
            if (binding.From < 0 || binding.To <= binding.From || string.IsNullOrWhiteSpace(binding.Profile.Id)
                || string.IsNullOrWhiteSpace(binding.Profile.Channels)
                || result.Any(b => b.Generation == binding.Generation && b.To > binding.From)
                || result.Any(b => b.Profile.Id == binding.Profile.Id && b.Profile != binding.Profile))
                throw new InvalidDataException("Conflicting confirmed power profiles.");
            result.Add(binding);
        }
        return result.ToArray();
    }

    internal static EfficiencyObservation Resolve(EfficiencyObservation value, IReadOnlyList<Binding> bindings)
    {
        if (value.ElectricalSource != "alternative-mqtt") return value;
        // A profile binding can only follow successful, per-slot raw Shelly
        // verification. It never turns an unmatched numeric epoch into proof.
        var verifiedProfile = value.Profile?.Method == "shelly-import-slot-v1" ? "profile:" + value.Profile.Id : null;
        var matches = bindings.Where(b => (b.Generation == value.Generation || verifiedProfile is not null && b.Generation == verifiedProfile)
            && b.From <= value.Time && value.ExpectedNext <= b.To).ToArray();
        if (matches.Select(b => b.Profile).Distinct().Skip(1).Any())
            throw new InvalidDataException("Conflicting confirmed power profiles for an observation.");
        var binding = matches.FirstOrDefault();
        return binding is null ? value : value with { Profile = binding.Profile };
    }
}
