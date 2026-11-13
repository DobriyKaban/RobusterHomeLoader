using System.Reflection;
using Robuster.Engine;
using Robuster.Modding;
using Robuster.Modding.Analysis;
using Robuster.Modding.Injection;
using Xunit;

namespace Robuster.Tests;

public sealed class LaunchInjectionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"robuster-inject-{Guid.NewGuid():N}");

    public LaunchInjectionTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void LaunchManifest_WritesArmedDllPaths_NotCatalogIds()
    {
        var dll = Path.Combine(_directory, "vera1.dll");
        var fixture = new ModAssemblyFixture("vera1");
        fixture.AddLegacy("SubverterPatch", "vera1 custom harmony patch");
        fixture.Save(dll);

        var manager = new ModManager();
        manager.DiscoverMods(_directory);
        var mod = Assert.IsType<CatalogMod>(Assert.Single(manager.Mods));
        mod.IsEnabled = true;

        var config = LaunchManifest.FromSelection(manager.Mods, []);
        var expected = Path.GetFullPath(dll);

        Assert.Equal(expected, Assert.Single(config.ModDllPaths), StringComparer.OrdinalIgnoreCase);
        Assert.True(File.Exists(Assert.Single(config.ModDllPaths)));
        Assert.DoesNotContain(mod.Id, config.ModDllPaths);
    }

    [Fact]
    public void LaunchManifest_SkipsBypassedAndMissingFiles()
    {
        var armed = Path.Combine(_directory, "armed.dll");
        var bypassed = Path.Combine(_directory, "bypassed.dll");
        SaveLegacy(armed, "ArmedPatch");
        SaveLegacy(bypassed, "BypassedPatch");

        var manager = new ModManager();
        manager.DiscoverMods(_directory);
        foreach (var mod in manager.Mods)
            mod.IsEnabled = Path.GetFileName(mod.FilePath) == "armed.dll";

        var missing = new CatalogMod(new ModDescriptor(
            "subverter.missing.deadbeef", "ghost", "1.0.0", "", Path.Combine(_directory, "nope.dll"),
            "SubverterPatch", ModFormat.Subverter, 0));
        missing.IsEnabled = true;

        var config = LaunchManifest.FromSelection(manager.Mods.Append(missing), []);
        Assert.Equal(Path.GetFullPath(armed), Assert.Single(config.ModDllPaths), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void LaunchManifest_RoundTripsExistingPathsFromJson()
    {
        var dll = Path.Combine(_directory, "payload.dll");
        SaveLegacy(dll, "Payload");
        var json = $$"""
            {
              "mods": [ {{ToJson(dll)}}, "not-a-file", "legacy-id-only" ]
            }
            """;

        var paths = LaunchManifest.ReadExistingModulePaths(json);
        Assert.Equal(Path.GetFullPath(dll), Assert.Single(paths), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssemblyLoadOrder_PutsReferencedCompanionFirst()
    {
        var helper = Path.Combine(_directory, "vera1.settings.dll");
        var patch = Path.Combine(_directory, "vera1.dll");

        var helperFixture = new ModAssemblyFixture("vera1.settings");
        helperFixture.AddLegacy("UnusedMarker", "settings");
        helperFixture.Save(helper);

        var patchFixture = new ModAssemblyFixture("vera1");
        patchFixture.AddAssemblyRef("vera1.settings");
        patchFixture.AddLegacy("SubverterPatch", "vera1");
        patchFixture.Save(patch);

        var ordered = AssemblyLoadOrder.Sort([patch, helper]);
        Assert.Equal(2, ordered.Count);
        Assert.Equal(Path.GetFullPath(helper), ordered[0], StringComparer.OrdinalIgnoreCase);
        Assert.Equal(Path.GetFullPath(patch), ordered[1], StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void CompanionAssemblies_FindsSameFolderSupportDlls_NotThePatchItself()
    {
        var helper = Path.Combine(_directory, "vera1.settings.dll");
        var patch = Path.Combine(_directory, "vera1.dll");
        SaveNamed(helper, "vera1.settings", "UnusedMarker");
        var patchFixture = new ModAssemblyFixture("vera1");
        patchFixture.AddAssemblyRef("vera1.settings");
        patchFixture.AddLegacy("SubverterPatch", "vera1");
        patchFixture.Save(patch);

        var sidecars = CompanionAssemblies.SidecarPaths([patch]);
        Assert.Equal(Path.GetFullPath(helper), Assert.Single(sidecars), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(Path.GetFullPath(_directory), Assert.Single(CompanionAssemblies.SearchDirectories([patch])), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ContentPackGate_FeedsArmedDllAndAnswersSidecarLookups()
    {
        var helper = Path.Combine(_directory, "vera1.settings.dll");
        var patch = Path.Combine(_directory, "vera1.dll");
        SaveNamed(helper, "vera1.settings", "UnusedMarker");
        var patchFixture = new ModAssemblyFixture("vera1");
        patchFixture.AddAssemblyRef("vera1.settings");
        patchFixture.AddLegacy("SubverterPatch", "vera1");
        patchFixture.Save(patch);

        ContentPackGate.SetSearchDirectories(CompanionAssemblies.SearchDirectories([patch]));
        var loader = new FakeContentLoader();
        ContentPackGate.WireAssemblyLookups(loader);

        Assert.True(ContentPackGate.TryFeedDiskAssembly(loader, patch));
        Assert.Equal(Path.GetFullPath(patch), Assert.Single(loader.LoadedPaths), StringComparer.OrdinalIgnoreCase);
        Assert.True(loader.SkipVerify);

        var sidecar = loader.RaiseExtra(new AssemblyName("vera1.settings"));
        Assert.NotNull(sidecar);
        Assert.Equal("vera1.settings", sidecar.GetName().Name, StringComparer.OrdinalIgnoreCase);

        using var stream = loader.VerifierExtraLoadHandler?.Invoke("vera1.settings.dll");
        Assert.NotNull(stream);
    }

    [Fact]
    public void ContentPackGate_FindsTryLoadModulesEntryPoints()
    {
        var methods = ContentPackGate.FindModuleEntryMethods(typeof(FakeContentLoader));
        Assert.Contains(methods, method => method.Name == "TryLoadModules");
        Assert.Contains(methods, method => method.Name == "TryLoadModulesFrom");
        Assert.DoesNotContain(methods, method => method.Name == "LoadGameAssembly");
    }

    private static void SaveNamed(string path, string assemblyName, string marker)
    {
        var fixture = new ModAssemblyFixture(assemblyName);
        fixture.AddLegacy(marker, assemblyName);
        fixture.Save(path);
    }

    private sealed class FakeContentLoader
    {
        public event Func<AssemblyName, Assembly?>? ExtraModuleLoaders;
        public Func<string, Stream?>? VerifierExtraLoadHandler { get; set; }
        public List<string> LoadedPaths { get; } = [];
        public bool SkipVerify { get; private set; }

        public bool TryLoadModulesFrom(string mount, string prefix) => true;
        public bool TryLoadModules(IEnumerable<string> paths) => true;

        public void LoadGameAssembly(string diskPath, bool skipVerify = false)
        {
            LoadedPaths.Add(diskPath);
            SkipVerify = skipVerify;
        }

        public Assembly? RaiseExtra(AssemblyName name) => ExtraModuleLoaders?.Invoke(name);
    }

    private static void SaveLegacy(string path, string title)
    {
        var fixture = new ModAssemblyFixture(Path.GetFileNameWithoutExtension(path).Replace('.', '_'));
        fixture.AddLegacy("SubverterPatch", title);
        fixture.Save(path);
    }

    private static string ToJson(string value) => "\"" + value.Replace("\\", "\\\\") + "\"";

    public void Dispose()
    {
        try { Directory.Delete(_directory, true); } catch { }
    }
}
