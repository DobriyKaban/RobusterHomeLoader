using Robuster.Core.Hub;
using Robuster.Core.Storage;

namespace Robuster.App.Services;

/// <summary>
/// Chooses which station a hung one may be swapped for. Pure, so the decision can be tested without
/// contacting anybody.
///
/// The rule that matters is that the replacement must serve the identical fork build. A station of
/// the same project but a different version would mean different content, and then the launcher is
/// not reconnecting the player — it is changing the game they asked to join. Staying inside the same
/// host suffix (the shards of one project) keeps the number of probes bounded, and preferring the
/// busier instance is the only cheap signal that a shard is alive: a station that is running a round
/// with people in it has, by definition, not stopped approving logins.
/// </summary>
public static class FailoverPlanner
{
    /// <summary>"f2.deadspace14.net" → "deadspace14.net": the tail every shard of the project shares.</summary>
    public static string? ShardsSuffix(string address)
    {
        var host = HostOf(address);
        if (string.IsNullOrEmpty(host)) return null;

        // An IP literal has no shard tail to share, and neither does a bare hostname.
        var kind = Uri.CheckHostName(host);
        if (kind == UriHostNameType.IPv4 || kind == UriHostNameType.IPv6) return null;

        var dot = host.IndexOf('.');
        return dot < 0 || dot == host.Length - 1 ? null : host[(dot + 1)..];
    }

    /// <summary>
    /// Host of an <c>ss14(s)://</c> address, or null. Player-typed addresses reach the parser as
    /// free text, and a malformed one must cost a missing suggestion, not an exception in the middle
    /// of a handshake report.
    /// </summary>
    private static string? HostOf(string address)
    {
        try
        {
            return HubApiClient.ParseSs14ToHttp(address)?.Host;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Candidate stations to probe, best first. <paramref name="limit"/> bounds the work: probing a
    /// whole cluster one /info request at a time would cost the player more patience than a hang.
    /// </summary>
    public static List<ServerDisplayItem> Candidates(
        string failedAddress,
        IEnumerable<ServerDisplayItem> hub,
        Func<ServerDisplayItem, bool>? isKnownBad = null,
        int limit = 6)
    {
        var suffix = ShardsSuffix(failedAddress);
        if (string.IsNullOrEmpty(suffix) || limit <= 0) return [];

        isKnownBad ??= _ => false;

        return hub
            .Where(s => !string.IsNullOrWhiteSpace(s.Address))
            .Where(s => !string.Equals(s.Address, failedAddress, StringComparison.OrdinalIgnoreCase))
            .Where(s => (HostOf(s.Address) ?? string.Empty).EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            .Where(s => !isKnownBad(s))
            // Busiest first: a running round with players is evidence the station still approves
            // logins, which is exactly the thing we are about to depend on.
            .OrderByDescending(s => s.Players)
            .ThenBy(s => s.Address, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    /// <summary>
    /// The reroute decision, as a pure rule: a station is avoided only when this machine has seen it
    /// hang on the handshake at least once <em>and</em> knows a station of the identical fork build
    /// that answered. The build comparison is enforced here rather than left to whoever produced the
    /// list, because "same build" is the whole safety of the substitution: rerouting to a different
    /// fork or version is not reconnecting the player, it is changing the game they asked to join.
    /// Everything else — a first visit, a refusal, a rejected token, an unknown build — is launched
    /// normally, because none of those says the station cannot accept a connection.
    /// </summary>
    public static string? PickRerouteTarget(ServerHealthEntry? entry, IReadOnlyList<ServerHealthEntry> answeredAlternatives)
    {
        if (entry is not { Verdict: ServerVerdict.Silent, Failures: >= 1 }) return null;
        if (string.IsNullOrEmpty(entry.ForkId) || string.IsNullOrEmpty(entry.BuildVersion)) return null;

        var target = answeredAlternatives.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Address) &&
            a.Verdict == ServerVerdict.Ok &&
            string.Equals(a.ForkId, entry.ForkId, StringComparison.Ordinal) &&
            string.Equals(a.BuildVersion, entry.BuildVersion, StringComparison.Ordinal));

        return target?.Address;
    }
}
