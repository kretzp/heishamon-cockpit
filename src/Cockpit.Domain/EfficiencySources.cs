namespace Cockpit.Domain;

public sealed record EfficiencyProfile(string Id, string Method, string Channels);
public sealed record EfficiencySession(string Generation, long From, long To);
public sealed record EfficiencyProvenance(EfficiencyProfile Profile, IReadOnlyList<EfficiencySession> Sessions);

// Exhausting a resource budget fails the entire request, never a successful
// partial month. The old 64-identity limit is only a presentation page size.
public sealed class EfficiencyResourceLimitException() : Exception("Efficiency source resource budget exceeded.");

internal sealed class EfficiencySourceLedger
{
    internal const int MaximumSources = 4096;
    private const int MaximumSessions = 65536;
    private readonly Dictionary<string, EfficiencySession> sessions = [];
    private EfficiencyProfile? profile;
    public void Observe(EfficiencyObservation value, long from, long to)
    {
        profile = value.Profile;
        var epoch = value.Generation!;
        if (sessions.TryGetValue(epoch, out var old)) sessions[epoch] = old with { From = Math.Min(old.From, from), To = Math.Max(old.To, to) };
        else {
            if (sessions.Count >= MaximumSessions) throw new EfficiencyResourceLimitException();
            sessions.Add(epoch, new(epoch, from, to));
        }
    }
    public void Merge(EfficiencyProvenance? value)
    {
        if (value is null) return;
        if (profile is not null && profile != value.Profile) throw new InvalidOperationException("Incompatible source provenance.");
        profile = value.Profile;
        foreach (var session in value.Sessions) {
            if (sessions.TryGetValue(session.Generation, out var old)) sessions[session.Generation] = old with { From = Math.Min(old.From, session.From), To = Math.Max(old.To, session.To) };
            else {
                if (sessions.Count >= MaximumSessions) throw new EfficiencyResourceLimitException();
                sessions.Add(session.Generation, session);
            }
        }
    }
    public EfficiencyProvenance? Result() => profile is null ? null : new(profile, sessions.Values.OrderBy(s => s.From).ToArray());
}
