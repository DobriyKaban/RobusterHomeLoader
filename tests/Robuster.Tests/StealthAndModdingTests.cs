using System.Reflection;
using Robuster.Modding.Stealth;
using Xunit;

namespace Robuster.Tests;

public class StealthAndModdingTests
{
    [Fact]
    public void StealthManager_Identifies_Harmony_And_Dynamic_Assemblies_As_Hidden()
    {
        var moddingAsm = typeof(StealthManager).Assembly;
        Assert.True(StealthManager.IsHiddenAsm(moddingAsm), "Modding assembly must be recognized as hidden");

        Assert.True(StealthManager.IsHiddenName("0Harmony"), "0Harmony must be recognized as hidden name");
        Assert.True(StealthManager.IsHiddenName("HarmonySharedState"), "HarmonySharedState must be recognized as hidden name");
        Assert.True(StealthManager.IsHiddenName("Anonymously Hosted DynamicMethods Assembly"), "Dynamic methods assembly must be hidden");

        Assert.False(StealthManager.IsHiddenName("System.Runtime"), "Vanilla system runtime must not be hidden");
        Assert.False(StealthManager.IsHiddenName("Robust.Client"), "Robust engine assembly must not be hidden");
    }

    [Fact]
    public void StealthManager_Applies_HideManifest_Correctly()
    {
        var manifest = new HideManifest
        {
            Systems = ["Content.Client.Hacks.WallhackSystem"],
            Comps = ["Content.Client.Hacks.WallhackComponent"],
            Ioc = ["Content.Client.Hacks.ISecretService"],
            Cvars = ["mod.wallhack_enabled", "debug.esp_radius"],
            Commands = ["open_secret_menu", "dump_mem"],
            StackNames = ["WallhackSystem"]
        };

        StealthManager.Apply(manifest);

        Assert.True(StealthManager.IsHiddenCommand("open_secret_menu"), "Hidden command must be recognized");
        Assert.True(StealthManager.IsHiddenCommand("dump_mem"), "Hidden command must be recognized");
        Assert.False(StealthManager.IsHiddenCommand("help"), "Vanilla command 'help' must remain visible");

        var testCvars = new[] { "game.fov", "mod.wallhack_enabled", "net.port", "debug.esp_radius" };
        var filteredCvars = StealthManager.LyingCvars(testCvars).ToList();

        Assert.Contains("game.fov", filteredCvars);
        Assert.Contains("net.port", filteredCvars);
        Assert.DoesNotContain("mod.wallhack_enabled", filteredCvars);
        Assert.DoesNotContain("debug.esp_radius", filteredCvars);
    }

    [Fact]
    public void StealthManager_Scrubs_Hidden_Lines_From_StackTrace()
    {
        var rawStackTrace = """
            at Robust.Client.GameController.Startup() in GameController.cs:line 120
            at HarmonyLib.PatchFunctions.UpdateWrapper() in PatchFunctions.cs:line 45
            at Robuster.Modding.Stealth.StealthManager.FromHidden() in StealthManager.cs:line 80
            at Content.Client.Entry.EntryPoint.Init() in EntryPoint.cs:line 200
            at Content.Client.Hacks.WallhackSystem.Update() in WallhackSystem.cs:line 15
            at Robust.Shared.Timing.GameLoop.Run() in GameLoop.cs:line 88
            """;

        var sanitized = StealthManager.LyingStackTrace(rawStackTrace);

        Assert.Contains("Robust.Client.GameController.Startup", sanitized);
        Assert.Contains("Content.Client.Entry.EntryPoint.Init", sanitized);
        Assert.Contains("Robust.Shared.Timing.GameLoop.Run", sanitized);

        Assert.DoesNotContain("HarmonyLib", sanitized);
        Assert.DoesNotContain("Robuster", sanitized);
        Assert.DoesNotContain("WallhackSystem", sanitized);
    }
}
