using Robuster.Core.Storage;
using Xunit;

namespace Robuster.Tests;

/// <summary>
/// Health has to outlive the process that observed it: the player who clicks a dead station for the
/// fourth time is entitled to be told so, and the station that did answer is the one worth offering
/// as the alternative of the same build.
/// </summary>
public sealed class ServerHealthTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"robuster_health_{Guid.NewGuid():N}.db");
    private readonly DatabaseService _db;

    public ServerHealthTests()
    {
        _db = new DatabaseService(_path);
        _db.InitializeAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task RepeatedSilence_CountsUp_AndASuccessResetsTheCounter()
    {
        var repo = new ServerHealthRepository(_db);

        var first = await repo.RecordAsync("f2.deadspace14.net", "dsfobos", "7dfb5fc", ServerVerdict.Silent, "молчала 45 с");
        Assert.Equal(1, first.Failures);

        var second = await repo.RecordAsync("f2.deadspace14.net", "dsfobos", "7dfb5fc", ServerVerdict.Silent, "молчала 45 с");
        Assert.Equal(2, second.Failures);
        Assert.Equal(ServerVerdict.Silent, second.Verdict);

        var stored = await repo.GetAsync("f2.deadspace14.net");
        Assert.Equal(2, stored!.Failures);

        var ok = await repo.RecordAsync("f2.deadspace14.net", "dsfobos", "7dfb5fc", ServerVerdict.Ok, "ответила");
        Assert.Equal(0, ok.Failures);
        Assert.Equal(ServerVerdict.Ok, ok.Verdict);
    }

    [Fact]
    public async Task WorkingAlternatives_AreSameBuild_AndExcludeTheFailingStation()
    {
        var repo = new ServerHealthRepository(_db);

        await repo.RecordAsync("f1.deadspace14.net", "dsfobos", "7dfb5fc", ServerVerdict.Ok, "ответила");
        await repo.RecordAsync("sf.deadspace14.net", "dsmonolith", "aeecffd", ServerVerdict.Ok, "ответила");
        await repo.RecordAsync("f3.deadspace14.net", "dsfobos", "7dfb5fc", ServerVerdict.Silent, "молчала");

        var alternatives = await repo.GetWorkingAlternativesAsync("dsfobos", "7dfb5fc", "f3.deadspace14.net");

        // Only the same fork build may be offered: a different build means different content, and
        // "try this other server" would then be "try a different game".
        Assert.Equal("f1.deadspace14.net", Assert.Single(alternatives).Address);
    }

    [Fact]
    public async Task UnknownBuild_HasNoSuggestions()
    {
        var repo = new ServerHealthRepository(_db);
        await repo.RecordAsync("f1.deadspace14.net", null, null, ServerVerdict.Ok, null);

        Assert.Empty(await repo.GetWorkingAlternativesAsync(null, null, "f2.deadspace14.net"));
        Assert.Null(await repo.GetAsync("nobody.deadspace14.net"));
    }

    public void Dispose()
    {
        _db.Dispose();
        try { if (File.Exists(_path)) File.Delete(_path); } catch { /* the OS will collect it */ }
    }
}
