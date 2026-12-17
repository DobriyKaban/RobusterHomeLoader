using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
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

    [Fact]
    public void SeditionBridge_BindsStandardAndExtendedDelegatesAndAppliesStealth()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var asmName = new AssemblyName($"SeditionTestMod_{suffix}");
        var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
        var modBuilder = asmBuilder.DefineDynamicModule("Main");

        var seditionType = modBuilder.DefineType("Sedition", TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Abstract | TypeAttributes.Sealed);
        seditionType.DefineField("hideDelegate", typeof(Action<Assembly>), FieldAttributes.Public | FieldAttributes.Static);
        seditionType.DefineField("hideManifestDelegate", typeof(Action<string[], string[], string[], string[], string[], string[]>), FieldAttributes.Public | FieldAttributes.Static);
        seditionType.DefineField("hideCommandsDelegate", typeof(Action<string[]>), FieldAttributes.Public | FieldAttributes.Static);
        seditionType.DefineField("hideNamespacesDelegate", typeof(Action<string[]>), FieldAttributes.Public | FieldAttributes.Static);
        seditionType.DefineField("logDelegate", typeof(Action<string>), FieldAttributes.Public | FieldAttributes.Static);
        var builtSedition = seditionType.CreateType();

        var secretTypeBuilder = modBuilder.DefineType($"SecretMod_{suffix}.HiddenFeature", TypeAttributes.Public | TypeAttributes.Class);
        var secretType = secretTypeBuilder.CreateType();

        var result = SeditionBridge.Bind(asmBuilder);

        Assert.True(result.Found);
        Assert.Contains("hideDelegate", result.BoundFields);
        Assert.Contains("hideManifestDelegate", result.BoundFields);
        Assert.Contains("hideCommandsDelegate", result.BoundFields);
        Assert.Contains("hideNamespacesDelegate", result.BoundFields);
        Assert.Contains("logDelegate", result.BoundFields);

        var hideDel = (Action<Assembly>)builtSedition.GetField("hideDelegate")!.GetValue(null)!;
        var manifestDel = (Action<string[], string[], string[], string[], string[], string[]>)builtSedition.GetField("hideManifestDelegate")!.GetValue(null)!;
        var cmdsDel = (Action<string[]>)builtSedition.GetField("hideCommandsDelegate")!.GetValue(null)!;
        var nsDel = (Action<string[]>)builtSedition.GetField("hideNamespacesDelegate")!.GetValue(null)!;

        var hiddenCmd = $"sedition_cmd_{suffix}";
        var manifestCmd = $"manifest_cmd_{suffix}";
        hideDel(asmBuilder);
        manifestDel([], [], [], [], [manifestCmd], [$"SeditionStack_{suffix}"]);
        cmdsDel([hiddenCmd]);
        nsDel([$"SecretMod_{suffix}."]);

        Assert.True(StealthManager.IsHiddenAsm(asmBuilder));
        Assert.True(StealthManager.IsHiddenCommand(hiddenCmd));
        Assert.True(StealthManager.IsHiddenCommand(manifestCmd));
        Assert.True(StealthManager.IsHiddenType(secretType));
        Assert.True(StealthManager.StackLineMentionsHidden($"at SeditionStack_{suffix}.Run()"));
    }

    [Fact]
    public void EnvironmentScrubber_And_LyingEnvironmentVariable_ShieldLoaderVars()
    {
        var key = "ROBUSTER_TEST_SECRET_" + Guid.NewGuid().ToString("N")[..8];
        Environment.SetEnvironmentVariable(key, "secret-value");

        var consumed = EnvironmentScrubber.Consume(key);
        Assert.Equal("secret-value", consumed);
        Assert.Null(Environment.GetEnvironmentVariable(key));

        var customVar = "CUSTOM_MOD_FLAG_" + Guid.NewGuid().ToString("N")[..8];
        StealthManager.Apply(new HideManifest { EnvVars = [customVar] });

        var before = StealthManager.GetMetrics().EnvProbesBlocked;
        Assert.Null(StealthManager.LyingEnvironmentVariable("sensitive", customVar));
        Assert.Null(StealthManager.LyingEnvironmentVariable("c:/path", "ROBUSTER_CONFIG_PATH"));
        Assert.Equal("vanilla", StealthManager.LyingEnvironmentVariable("vanilla", "PATH"));
        Assert.True(StealthManager.GetMetrics().EnvProbesBlocked >= before + 2);
    }

    [Fact]
    public void TypeCloak_And_AssemblyLoadSilencer_And_LoadContextFilter_BehaveSafely()
    {
        var alc = new AssemblyLoadContext("PayloadLoadContext", isCollectible: true);
        try
        {
            var filteredContexts = StealthManager.LyingManifest([AssemblyLoadContext.Default, alc]).ToList();
            Assert.Contains(AssemblyLoadContext.Default, filteredContexts);
            Assert.DoesNotContain(alc, filteredContexts);
        }
        finally
        {
            alc.Unload();
        }

        Assert.False(AssemblyLoadSilencer.IsSuppressed);
        using (AssemblyLoadSilencer.Suppress())
        {
            Assert.True(AssemblyLoadSilencer.IsSuppressed);
            using (AssemblyLoadSilencer.Suppress(global: true))
            {
                Assert.True(AssemblyLoadSilencer.IsSuppressed);
            }
            Assert.True(AssemblyLoadSilencer.IsSuppressed);
        }
        Assert.False(AssemblyLoadSilencer.IsSuppressed);

        Assert.False(StealthManager.IsEngineViewForced());
        using (StealthManager.ForceEngineView())
        {
            Assert.True(StealthManager.IsEngineViewForced());
        }
        Assert.False(StealthManager.IsEngineViewForced());
    }
}
