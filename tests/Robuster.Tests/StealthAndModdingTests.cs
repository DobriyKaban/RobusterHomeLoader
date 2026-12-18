using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Robuster.Core.Storage;
using Robuster.Engine;
using Robuster.Modding;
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

    [Fact]
    public void StealthManager_FiltersHiddenMarkerTypes_Components_And_CapturedCVars()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"WareTest_{suffix}"), AssemblyBuilderAccess.Run);
        var modBuilder = asmBuilder.DefineDynamicModule("Main");

        var subverterType = modBuilder.DefineType("SubverterPatch", TypeAttributes.Public | TypeAttributes.Class).CreateType();
        var marseyType = modBuilder.DefineType("MarseyPatch", TypeAttributes.Public | TypeAttributes.Class).CreateType();
        var seditionType = modBuilder.DefineType("Sedition", TypeAttributes.Public | TypeAttributes.Class).CreateType();
        var compType = modBuilder.DefineType($"RobustWare.Feature_{suffix}", TypeAttributes.Public | TypeAttributes.Class).CreateType();

        Assert.True(StealthManager.IsHiddenType(subverterType));
        Assert.True(StealthManager.IsHiddenType(marseyType));
        Assert.True(StealthManager.IsHiddenType(seditionType));

        StealthManager.RegisterHiddenAssembly(asmBuilder);
        Assert.True(StealthManager.IsHiddenType(compType));

        var hiddenComp = Activator.CreateInstance(compType)!;
        var filteredComps = StealthManager.LyingComponents<object>(["vanilla", hiddenComp]).ToList();
        Assert.Single(filteredComps);
        Assert.Equal("vanilla", filteredComps[0]);

        var cvarName = $"esp.autocvar_{suffix}";
        StealthManager.RegisterHiddenCVar(cvarName);
        var cvars = StealthManager.LyingCvars(["Vanilla.setting", cvarName]).ToList();
        Assert.Contains("Vanilla.setting", cvars);
        Assert.DoesNotContain(cvarName, cvars);
    }

    [Fact]
    public void RuntimeStealthActivator_ActivatesSafelyWithoutCrashingInTestHost()
    {
        var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"RuntimeInject_{Guid.NewGuid():N}"), AssemblyBuilderAccess.Run);
        RuntimeStealthActivator.ActivateForInjectedAssembly(asmBuilder);
        Assert.True(StealthManager.IsHiddenAsm(asmBuilder));
    }

    [Fact]
    public void TypeCloak_CachesTypesPerAssemblySeparately()
    {
        TypeCloak.EnableCache();
        var asmA = typeof(StealthManager).Assembly;
        var asmB = typeof(GameLoggingOptions).Assembly;

        TypeCloak.StoreCachedTypes(asmA, [typeof(StealthManager)]);
        TypeCloak.StoreCachedTypes(asmB, [typeof(GameLoggingOptions)]);

        Assert.True(TypeCloak.TryGetCachedTypes(asmA, out var cachedA));
        Assert.True(TypeCloak.TryGetCachedTypes(asmB, out var cachedB));
        Assert.Single(cachedA);
        Assert.Single(cachedB);
        Assert.Equal(typeof(StealthManager), cachedA[0]);
        Assert.Equal(typeof(GameLoggingOptions), cachedB[0]);
    }

    [Fact]
    public async Task GameLoggingOptions_RoundTripsConfigAndLaunchManifest()
    {
        var root = Path.Combine(Path.GetTempPath(), "RobusterLogTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable("ROBUSTER_DATA_DIR", root);

        try
        {
            var db = new DatabaseService(Path.Combine(root, "launcher.db"));
            await db.InitializeAsync();
            var config = new ConfigRepository(db);
            var options = new GameLoggingOptions(
                LogClient: true,
                SeparateModLogger: true,
                LogLoader: true,
                LogLoaderDebug: true,
                LogLoaderTrace: false,
                LogLauncherFile: false,
                LogLauncherVerbose: true);

            await GameLoggingOptions.SaveAsync(config, options);
            var loaded = await GameLoggingOptions.LoadAsync(config);

            Assert.Equal(options, loaded);

            var manifest = LaunchManifest.FromSelection([], [], loaded);
            Assert.NotNull(manifest.Logging);
            Assert.True(manifest.Logging!.Enabled);
            Assert.True(manifest.Logging.Debug);
            Assert.False(manifest.Logging.Trace);
            Assert.True(manifest.Logging.Separate);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ROBUSTER_DATA_DIR", null);
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RobusterLogSettings_GatesLevelsCorrectly()
    {
        var prevInfo = RobusterLogSettings.EnableLoaderLogs;
        var prevDebug = RobusterLogSettings.EnableDebug;
        var prevTrace = RobusterLogSettings.EnableTrace;
        var originalOut = Console.Out;

        try
        {
            using var writer = new StringWriter();
            Console.SetOut(writer);

            var log = RobusterLog.ForContext("TestCat");
            RobusterLogSettings.Configure(enableLoaderLogs: false, enableDebug: false, enableTrace: false);
            log.Information("hidden-info");
            log.Debug("hidden-debug");
            log.Trace("hidden-trace");

            RobusterLogSettings.Configure(enableLoaderLogs: true, enableDebug: true, enableTrace: true);
            log.Information("shown-info");
            log.Debug("shown-debug");
            log.Trace("shown-trace");

            var output = writer.ToString();
            Assert.DoesNotContain("hidden-info", output);
            Assert.DoesNotContain("hidden-debug", output);
            Assert.DoesNotContain("hidden-trace", output);
            Assert.Contains("shown-info", output);
            Assert.Contains("shown-debug", output);
            Assert.Contains("shown-trace", output);
        }
        finally
        {
            Console.SetOut(originalOut);
            RobusterLogSettings.Configure(prevInfo, prevDebug, prevTrace);
        }
    }

    [Fact]
    public void RobusterLog_FormatsSerilogNamedPlaceholders()
    {
        var prevInfo = RobusterLogSettings.EnableLoaderLogs;
        var prevDebug = RobusterLogSettings.EnableDebug;
        var prevTrace = RobusterLogSettings.EnableTrace;
        var originalOut = Console.Out;

        try
        {
            using var writer = new StringWriter();
            Console.SetOut(writer);

            var log = RobusterLog.ForContext("FmtCat");
            RobusterLogSettings.Configure(enableLoaderLogs: true, enableDebug: true, enableTrace: true);
            log.Information("Bound {Assembly} with {Count:D2} and {{Literal}}", "TestMod", 3);

            var output = writer.ToString();
            Assert.Contains("Bound TestMod with 03 and {Literal}", output);
            Assert.DoesNotContain("{Assembly}", output);
        }
        finally
        {
            Console.SetOut(originalOut);
            RobusterLogSettings.Configure(prevInfo, prevDebug, prevTrace);
        }
    }

    [Fact]
    public void SeditionBridge_TryInvokeSubverterEntry_InvokesMarseyEntry_WhenSubverterPatchHasNoEntry()
    {
        var asmName = new AssemblyName("MarseyEntryDynamicTest");
        var asmBuilder = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            asmName,
            System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var moduleBuilder = asmBuilder.DefineDynamicModule("MainModule");

        var subverterTypeBuilder = moduleBuilder.DefineType(
            "SubverterPatch",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class);
        subverterTypeBuilder.CreateType();

        var entryTypeBuilder = moduleBuilder.DefineType(
            "MarseyEntry",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class);
        var invokedField = entryTypeBuilder.DefineField(
            "Invoked",
            typeof(bool),
            FieldAttributes.Public | FieldAttributes.Static);

        var entryMethodBuilder = entryTypeBuilder.DefineMethod(
            "Entry",
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(void),
            Type.EmptyTypes);
        var il = entryMethodBuilder.GetILGenerator();
        il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4_1);
        il.Emit(System.Reflection.Emit.OpCodes.Stsfld, invokedField);
        il.Emit(System.Reflection.Emit.OpCodes.Ret);

        var entryType = entryTypeBuilder.CreateType();
        Assert.NotNull(entryType);

        var result = SeditionBridge.TryInvokeSubverterEntry(asmBuilder);
        Assert.True(result);
        Assert.Equal(true, entryType!.GetField("Invoked")!.GetValue(null));
    }

    [Fact]
    public void CallSiteUninliner_EnsureCallersUninlined_HandlesEmptyPatchedSet()
    {
        var uninlined = Robuster.Modding.Injection.CallSiteUninliner.EnsureCallersUninlined();
        Assert.True(uninlined >= 0);
    }

    private sealed class FakeModLoader
    {
        public Assembly? LastInitialized { get; private set; }
        private void InitMod(Assembly assembly) => LastInitialized = assembly;
    }

    [Fact]
    public void ContentPackGate_TryInitLoadedAssembly_InvokesPrivateInitMod()
    {
        var loader = new FakeModLoader();
        var asm = typeof(FakeModLoader).Assembly;

        var ok = Robuster.Modding.Injection.ContentPackGate.TryInitLoadedAssembly(loader, asm);

        Assert.True(ok);
        Assert.Same(asm, loader.LastInitialized);
    }
}
