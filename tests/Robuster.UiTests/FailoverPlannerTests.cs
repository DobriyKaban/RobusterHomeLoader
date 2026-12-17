using Avalonia.Headless.XUnit;
using Robuster.App.Services;
using Robuster.App.ViewModels;
using Robuster.Core.Hub;
using Robuster.Core.Storage;
using Robuster.Core.Storage;
using Xunit;

namespace Robuster.UiTests;

/// <summary>
/// The shard choices below are the real deadspace14 cluster as the hub described it on 2026-12-17,
/// when f2 and f3 stopped answering the handshake while f1 and sf served the same builds. That is
/// the situation this planner exists for: the replacement has to be another instance of the very
/// same client build, and nothing else.
/// </summary>
public sealed class FailoverPlannerTests
{
    private static ServerDisplayItem Station(string address, string name, int players) => new()
    {
        Address = address,
        Name = name,
        Players = players,
        MaxPlayers = 200
    };

    private static List<ServerDisplayItem> Cluster() =>
    [
        Station("ss14s://f1.deadspace14.net", "МЁРТВЫЙ КОСМОС 🚀 ГОРИЗОНТ [HRP+] [TTS]", 36),
        Station("ss14s://f2.deadspace14.net", "МЁРТВЫЙ КОСМОС 🚀 Титан [TTS]", 94),
        Station("ss14s://f3.deadspace14.net", "МЁРТВЫЙ КОСМОС 🚀 Деймос [TTS]", 21),
        Station("ss14s://s1.deadspace14.net", "МЁРТВЫЙ КОСМОС 🚩 Союз-1 [TTS]", 5),
        Station("ss14s://sf.deadspace14.net", "МЁРТВЫЙ КОСМОС 🌠 Сектор Колосс [Frontier]", 63),
        Station("ss14s://ss14.ministation.ru", "MiniStation", 120),
        Station("ss14://176.114.85.21:27021", "DREAM PVP", 40)
    ];

    [Theory]
    [InlineData("ss14s://f2.deadspace14.net", "deadspace14.net")]
    [InlineData("ss14://f1.deadspace14.net:1212", "deadspace14.net")]
    [InlineData("ss14s://server.ss14.org/venus/", "ss14.org")]
    [InlineData("ss14://176.114.85.21:27021", null)]
    [InlineData("ss14://localhost:1212", null)]
    [InlineData("not an address", null)]
    public void ShardsSuffix_is_the_tail_every_shard_of_one_project_shares(string address, string? expected)
        => Assert.Equal(expected, FailoverPlanner.ShardsSuffix(address));

    [Fact]
    public void Candidates_stay_inside_the_cluster_and_skip_the_hung_station()
    {
        var candidates = FailoverPlanner.Candidates("ss14s://f2.deadspace14.net", Cluster());

        Assert.DoesNotContain(candidates, c => c.Address == "ss14s://f2.deadspace14.net");
        // ministation.ru and a bare IP are not shards of the same project: proposing them would mean
        // a different game, not a different server.
        Assert.DoesNotContain(candidates, c => c.Address.Contains("ministation", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(candidates, c => c.Address.Contains("176.114.85.21", StringComparison.OrdinalIgnoreCase));
        // Five deadspace shards minus the hung one: f1, f3, s1, sf.
        Assert.Equal(4, candidates.Count);
    }

    [Fact]
    public void Candidates_prefer_the_busiest_shard()
    {
        var candidates = FailoverPlanner.Candidates("ss14s://f2.deadspace14.net", Cluster());

        // sf carries 63 players, f1 36, f3 21, s1 5. A station running a round with people in it has
        // not stopped approving logins, which is the property the fallback depends on.
        Assert.Equal("ss14s://sf.deadspace14.net", candidates[0].Address);
        Assert.Equal("ss14s://f1.deadspace14.net", candidates[1].Address);
        Assert.Equal("ss14s://s1.deadspace14.net", candidates[^1].Address);
    }

    [Fact]
    public void Candidates_bound_the_probe_work_and_skip_shards_seen_silent()
    {
        var candidates = FailoverPlanner.Candidates(
            "ss14s://f2.deadspace14.net",
            Cluster(),
            isKnownBad: s => s.Address is "ss14s://sf.deadspace14.net" or "ss14s://f1.deadspace14.net",
            limit: 2);

        Assert.Equal(
            new[] { "ss14s://f3.deadspace14.net", "ss14s://s1.deadspace14.net" },
            candidates.Select(c => c.Address));
    }

    [Fact]
    public void Candidates_are_empty_when_there_is_nothing_to_probe()
    {
        Assert.Empty(FailoverPlanner.Candidates("ss14://176.114.85.21:27021", Cluster()));
        Assert.Empty(FailoverPlanner.Candidates("ss14s://f2.deadspace14.net", Cluster(), limit: 0));
        Assert.Empty(FailoverPlanner.Candidates("ss14s://f2.deadspace14.net", []));
    }

    private static ServerHealthEntry Health(string address, ServerVerdict verdict, int failures, string fork = "dsfobos", string build = "7dfb5fcda417e30edcf3e1795ac51e845f31900d")
        => new(address, fork, build, verdict, null, failures, DateTimeOffset.UtcNow);

    [Fact]
    public void Reroute_only_away_from_a_station_seen_silent_and_only_towards_an_answered_same_build()
    {
        // f2 hung before, f1 answered with the identical build: skip the dead one entirely.
        Assert.Equal(
            "ss14s://f1.deadspace14.net",
            FailoverPlanner.PickRerouteTarget(
                Health("ss14s://f2.deadspace14.net", ServerVerdict.Silent, 2),
                [Health("ss14s://f1.deadspace14.net", ServerVerdict.Ok, 0)]));

        // First visit: nothing is known, so the station gets its chance.
        Assert.Null(FailoverPlanner.PickRerouteTarget(null, []));

        // Silent but no same-build station is known to have answered: launching is still the only
        // way to learn anything, and a different build would be a different game.
        Assert.Null(FailoverPlanner.PickRerouteTarget(Health("ss14s://f2.deadspace14.net", ServerVerdict.Silent, 3), []));
        Assert.Null(FailoverPlanner.PickRerouteTarget(
            Health("ss14s://f2.deadspace14.net", ServerVerdict.Silent, 3),
            [Health("ss14s://sf.deadspace14.net", ServerVerdict.Ok, 0, fork: "dsmonolith", build: "aeecffdcb593c9746522da53cc0e2da48570dcc4")]));

        // A refusal or a rejected token is about the player or the account, not about the station's
        // ability to answer: another server would say the same thing back.
        Assert.Null(FailoverPlanner.PickRerouteTarget(
            Health("ss14s://f2.deadspace14.net", ServerVerdict.Refused, 5), [Health("ss14s://f1.deadspace14.net", ServerVerdict.Ok, 0)]));
        Assert.Null(FailoverPlanner.PickRerouteTarget(
            Health("ss14s://f2.deadspace14.net", ServerVerdict.AuthRejected, 5), [Health("ss14s://f1.deadspace14.net", ServerVerdict.Ok, 0)]));

        // The player closed the client: that is not evidence about the station.
        Assert.Null(FailoverPlanner.PickRerouteTarget(
            Health("ss14s://f2.deadspace14.net", ServerVerdict.Interrupted, 0), [Health("ss14s://f1.deadspace14.net", ServerVerdict.Ok, 0)]));
    }
}

/// <summary>
/// The fallback changes which server the player lands on, so it has to be switchable, and the switch
/// has to survive a restart like every other setting.
/// </summary>
public sealed class FailoverSettingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"robuster-failover-{Guid.NewGuid():N}");

    [AvaloniaFact]
    public async Task Failover_defaults_on_and_remembers_being_turned_off()
    {
        Directory.CreateDirectory(_directory);
        var db = new DatabaseService(Path.Combine(_directory, "launcher.db"));
        await db.InitializeAsync();
        var config = new ConfigRepository(db);

        var first = new SettingsViewModel(config);
        Assert.True(first.IsFailoverEnabled);

        first.IsFailoverEnabled = false;
        Assert.False(await config.GetValueAsync("launch.failover", true));

        // A new launch of the launcher reads the same key back; the default must not win again.
        var second = new SettingsViewModel(config);
        Assert.False(second.IsFailoverEnabled);

        db.Dispose();
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, true); } catch { /* the OS will collect it */ }
    }
}
