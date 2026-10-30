using Robuster.Modding;
using Xunit;

namespace Robuster.Tests;

public sealed class ModDiscoveryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"robuster-discovery-{Guid.NewGuid():N}");

    public ModDiscoveryTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void LegacyMarkerIsDetectedWithoutGameDependenciesOrStaticInitialization()
    {
        var name = "LegacyFixture_" + Guid.NewGuid().ToString("N");
        var fixture = new ModAssemblyFixture(name);
        fixture.AddLegacy("MarseyPatch", "Sample Legacy Mod");
        fixture.Save(Path.Combine(_directory, "legacy.dll"));
        var manager = new ModManager();
        manager.DiscoverMods(_directory);
        var mod = Assert.IsType<CatalogMod>(Assert.Single(manager.Mods));
        Assert.Equal("Sample Legacy Mod", mod.Name);
        Assert.Equal(ModFormat.Marsey, mod.Format);
    }

    [Fact]
    public void ExcludedDependenciesAreFilteredOut()
    {
        Assert.True(ModMetadataReader.IsExcludedDependency("System.Text.Json"));
        Assert.True(ModMetadataReader.IsExcludedDependency("Microsoft.Web.WebView2.Core"));
        Assert.True(ModMetadataReader.IsExcludedDependency("Hexa.NET.ImGui"));
        Assert.True(ModMetadataReader.IsExcludedDependency("MinHook.NET"));
        Assert.True(ModMetadataReader.IsExcludedDependency("WindowsBase"));
        Assert.True(ModMetadataReader.IsExcludedDependency("PresentationCore"));
        Assert.False(ModMetadataReader.IsExcludedDependency("RobustWare"));
        Assert.False(ModMetadataReader.IsExcludedDependency("CerberusWareV3"));
    }

    [Fact]
    public void UserModsHookExtractionTest()
    {
        var modsDir = @"C:\Users\DobriyKaban\AppData\Roaming\RobusterHomeLoader\mods";
        if (!Directory.Exists(modsDir)) return;
        var reader = new ModMetadataReader();
        var files = Directory.EnumerateFiles(modsDir, "*.dll");
        var detectedFiles = new List<string>();
        foreach (var p in files)
        {
            var file = Path.GetFileName(p);
            var descriptors = reader.Read(p);
            if (descriptors.Count > 0)
                detectedFiles.Add(file);
        }

        // Verify that known dependencies are NOT detected
        Assert.DoesNotContain("Hexa.NET.ImGui.dll", detectedFiles);
        Assert.DoesNotContain("MinHook.NET.dll", detectedFiles);
        Assert.DoesNotContain("PresentationCore.dll", detectedFiles);
        Assert.DoesNotContain("PresentationFramework.dll", detectedFiles);
        Assert.DoesNotContain("WindowsBase.dll", detectedFiles);
        Assert.DoesNotContain("Microsoft.Web.WebView2.Core.dll", detectedFiles);
    }

    [Fact]
    public void MutableLegacyMetadataUsesAssemblyNameWithoutExecutingInitializer()
    {
        var name = "MutableFixture_" + Guid.NewGuid().ToString("N");
        var fixture = new ModAssemblyFixture(name);
        fixture.AddLegacy(mutableMetadata: true);
        fixture.Save(Path.Combine(_directory, "mutable.dll"));
        var manager = new ModManager();
        manager.DiscoverMods(_directory);
        var mod = Assert.Single(manager.Mods);
        Assert.Equal(name, mod.Name);
        Assert.Contains("unavailable", mod.Description);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == name);
    }

    [Theory]
    [InlineData(false, "ModernMod")]
    [InlineData(true, "InheritedMod")]
    public void ModernImplementationIsCataloguedWithoutConstructors(bool inherited, string entryPoint)
    {
        var name = "ModernFixture_" + Guid.NewGuid().ToString("N");
        var fixture = new ModAssemblyFixture(name);
        fixture.AddModern(inherited);
        fixture.AddMissingDependencyType();
        fixture.Save(Path.Combine(_directory, "modern.dll"));
        var manager = new ModManager();
        manager.DiscoverMods(_directory);
        var mod = Assert.IsType<CatalogMod>(Assert.Single(manager.Mods));
        Assert.Equal(ModFormat.Robuster, mod.Format);
        Assert.Equal(entryPoint, mod.EntryPointType);
        Assert.Empty(manager.Issues);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == name);
    }

    [Fact]
    public void ActualHarmonyAttributesAreDetectedButReferencesAloneAreIgnored()
    {
        var referenceOnly = new ModAssemblyFixture("HarmonySupport_" + Guid.NewGuid().ToString("N"));
        referenceOnly.AddHarmonyType(withAttribute: false);
        referenceOnly.Save(Path.Combine(_directory, "support.dll"));
        var patch = new ModAssemblyFixture("HarmonyFixture_" + Guid.NewGuid().ToString("N"));
        patch.AddHarmonyType(withAttribute: true);
        patch.AddMissingDependencyType();
        patch.Save(Path.Combine(_directory, "patch.dll"));
        var manager = new ModManager();
        manager.DiscoverMods(_directory);
        var mod = Assert.IsType<CatalogMod>(Assert.Single(manager.Mods));
        Assert.Equal(ModFormat.Harmony, mod.Format);
        Assert.Equal(1, mod.Descriptor.HarmonyPatchCount);
        Assert.Equal(2, manager.ScannedAssemblies);
    }

    [Fact]
    public void InstancePatchRecordsAreNotModsAndDualMarkersAreReported()
    {
        var record = new ModAssemblyFixture("PatchRecordFixture");
        record.AddInstancePatchRecord();
        record.Save(Path.Combine(_directory, "record.dll"));
        var ambiguous = new ModAssemblyFixture("DualMarkerFixture");
        ambiguous.AddLegacy("MarseyPatch");
        ambiguous.AddLegacy("SubverterPatch");
        ambiguous.Save(Path.Combine(_directory, "ambiguous.dll"));
        var manager = new ModManager();
        manager.DiscoverMods(_directory);
        Assert.Empty(manager.Mods);
        Assert.Contains("неоднозначен", Assert.Single(manager.Issues).Message);
    }

    [Fact]
    public void MultipleRootsKeepEarlierResultsAndCorruptDllDoesNotHideMods()
    {
        var first = Path.Combine(_directory, "first");
        var empty = Path.Combine(_directory, "empty");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(empty);
        var fixture = new ModAssemblyFixture("MultiRootFixture");
        fixture.AddLegacy("MarseyPatch");
        var path = Path.Combine(first, "patch.dll");
        fixture.Save(path);
        File.WriteAllText(Path.Combine(first, "broken.dll"), "not a dll");
        var manager = new ModManager();
        manager.DiscoverMods([first, first, empty]);
        var mod = Assert.Single(manager.Mods);
        Assert.Single(manager.Issues);
        Assert.Equal(2, manager.ScannedAssemblies);
        using var replaceable = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Single(manager.GetSelectedMods([mod.Id]));
        Assert.Empty(manager.GetSelectedMods(["not-selected"]));
        mod.IsEnabled = false;
        Assert.Empty(manager.GetSelectedMods([mod.Id]));
    }

    public void Dispose() => Directory.Delete(_directory, true);
}
