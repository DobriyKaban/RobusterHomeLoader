using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Text;
using HarmonyLib;
using Robuster.Engine;
using Xunit;

namespace Robuster.Tests;

public sealed class RuntimeInjectorTests
{
    [Fact]
    public void BuildScratchPage_EncodesStringsAndJumpsAtExpectedOffsets()
    {
        var bootstrap = @"C:\injector\bootstrap.dll";
        var payload = @"C:\mods\SamplePatch.dll";
        var page = RuntimeInjectorService.BuildScratchPage(
            bootstrap,
            payload,
            "",
            "Initialize",
            0x00000200_00000000UL,
            0x00007FF8_00001000UL,
            0x00007FF8_00002000UL,
            0x00007FF8_00003000UL);

        Assert.Equal(0x2000, page.Length);
        Assert.Equal(0x48, page[0]);
        Assert.Equal(0x2E, page[30]);
        Assert.Equal(0x10, page[60]);
        Assert.Equal(0x05, page[76]);
        Assert.Equal(0xB9, page[77]);

        var dataText = Encoding.Unicode.GetString(page, 0x1000, 200);
        Assert.StartsWith(bootstrap + "\0" + payload + "\0\0Initialize\0", dataText);

        var pageTextAscii = Encoding.ASCII.GetString(page, 0x1000, 400);
        Assert.Contains("payload_loader_start\0", pageTextAscii);
    }

    [Fact]
    public void BuildScratchPage_ThrowsWhenPathsExceedScratchLimit()
    {
        var huge = new string('a', 5000);
        Assert.Throws<InvalidOperationException>(() => RuntimeInjectorService.BuildScratchPage(
            huge,
            huge,
            "",
            "Initialize",
            0x100000,
            1,
            2,
            3));
    }

    [Theory]
    [InlineData(0u, "Успешно")]
    [InlineData(0x80070002u, "Файл сборки payload не найден")]
    [InlineData(0x80070005u, "Отказано в доступе (проверьте права и антивирус)")]
    [InlineData(0x80008082u, "Hostfxr: не загружен в целевой процесс")]
    [InlineData(0x80131513u, "Не найден метод Initialize()/Entry() и классы [HarmonyPatch]")]
    public void DecodeHResult_ReturnsClearDiagnosticMessages(uint code, string expected)
    {
        Assert.Equal(expected, RuntimeInjectorService.DecodeHResult(code));
    }

    [Fact]
    public void GetDiagnostics_ReportsPlatformAndComponentPresence()
    {
        var injector = new RuntimeInjectorService();
        var diag = injector.GetDiagnostics();

        Assert.Equal(OperatingSystem.IsWindows() && Environment.Is64BitProcess, diag.IsPlatformSupported);
        if (injector.IsInjectorAvailable)
        {
            Assert.True(diag.HasBootstrapDll);
            Assert.True(diag.HasPayloadHelperDll);
            Assert.False(string.IsNullOrWhiteSpace(diag.BootstrapDirectory));
        }
    }

    [Fact]
    public async Task InjectAsync_MissingPayloadReturnsFileNotFound()
    {
        var injector = new RuntimeInjectorService();
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.dll");

        var result = await injector.InjectAsync(Environment.ProcessId, missingPath);

        Assert.False(result.Success);
    }

    [Fact]
    public void TrackAndUntrackGameProcess_DoesNotThrow()
    {
        var injector = new RuntimeInjectorService();
        using var current = Process.GetCurrentProcess();
        injector.TrackGameProcess(current);
        injector.UntrackGameProcess(current.Id);
    }

    [Fact]
    public void PayloadHotReload_ResolvesCompanionAssemblyWithoutDepsJson()
    {
        var injector = new RuntimeInjectorService();
        var bootstrapDir = injector.ResolveBootstrapDirectory();
        Assert.NotNull(bootstrapDir);

        var hotReloadPath = Path.Combine(bootstrapDir!, "Payload.HotReload.dll");
        var tempDir = Path.Combine(Path.GetTempPath(), "RobusterPayloadAlcTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var depPath = Path.Combine(tempDir, "CompanionDep.dll");
            var depBuilder = new PersistedAssemblyBuilder(new AssemblyName("CompanionDep"), typeof(object).Assembly);
            var depMod = depBuilder.DefineDynamicModule("CompanionDep.dll");
            var depType = depMod.DefineType("CompanionDep.Helper", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            var depMethod = depType.DefineMethod("Ping", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes);
            var depIl = depMethod.GetILGenerator();
            depIl.Emit(OpCodes.Ldc_I4, 42);
            depIl.Emit(OpCodes.Ret);
            depType.CreateType();
            depBuilder.Save(depPath);

            var mainPath = Path.Combine(tempDir, "MainPayload.dll");
            var mainBuilder = new PersistedAssemblyBuilder(new AssemblyName("MainPayload"), typeof(object).Assembly);
            mainBuilder.DefineDynamicModule("MainPayload.dll");
            mainBuilder.Save(mainPath);

            var hotReloadAsm = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(a =>
                    string.Equals(a.GetName().Name, "Payload.HotReload", StringComparison.OrdinalIgnoreCase))
                ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(hotReloadPath);

            var alcType = hotReloadAsm.GetType("Payload.HotReload.PayloadLoadContext", throwOnError: true)!;
            var context = (AssemblyLoadContext)Activator.CreateInstance(
                alcType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: [mainPath, tempDir],
                culture: null)!;
            try
            {
                context.LoadFromAssemblyPath(mainPath);
                var loadedDep = context.LoadFromAssemblyName(new AssemblyName("CompanionDep"));
                var value = loadedDep.GetType("CompanionDep.Helper")!.GetMethod("Ping")!.Invoke(null, null);
                Assert.Equal(42, value);
            }
            finally
            {
                context.Unload();
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RuntimeUninliner_UninlinesPatchedTinyMethodInLoadedGameAssembly()
    {
        var injector = new RuntimeInjectorService();
        var bootstrapDir = injector.ResolveBootstrapDirectory();
        Assert.NotNull(bootstrapDir);

        var hotReloadPath = Path.Combine(bootstrapDir!, "Payload.HotReload.dll");
        var tempDir = Path.Combine(Path.GetTempPath(), "RobusterUninlineTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var hostAlc = new AssemblyLoadContext("RobustTestHost_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        var harmonyId = "robuster.test.uninline." + Guid.NewGuid().ToString("N");
        var harmony = new Harmony(harmonyId);

        try
        {
            var hostAsmName = "Robust.UninlineTestHost_" + Guid.NewGuid().ToString("N");
            var hostPath = Path.Combine(tempDir, hostAsmName + ".dll");
            var ab = new PersistedAssemblyBuilder(new AssemblyName(hostAsmName), typeof(object).Assembly);
            var mod = ab.DefineDynamicModule(hostAsmName + ".dll");
            var tb = mod.DefineType("Robust.Client.TestClyde", TypeAttributes.NotPublic | TypeAttributes.Sealed);
            var sinkField = tb.DefineField("_sink", typeof(int), FieldAttributes.Public);

            var swapMb = tb.DefineMethod("SwapAllBuffers", MethodAttributes.Private, typeof(void), Type.EmptyTypes);
            var swapIl = swapMb.GetILGenerator();
            swapIl.Emit(OpCodes.Ldarg_0);
            swapIl.Emit(OpCodes.Ldarg_0);
            swapIl.Emit(OpCodes.Ldfld, sinkField);
            swapIl.Emit(OpCodes.Ldc_I4_1);
            swapIl.Emit(OpCodes.Add);
            swapIl.Emit(OpCodes.Stfld, sinkField);
            swapIl.Emit(OpCodes.Ret);

            var renderMb = tb.DefineMethod("Render", MethodAttributes.Public, typeof(int), Type.EmptyTypes);
            var renderIl = renderMb.GetILGenerator();
            var accLocal = renderIl.DeclareLocal(typeof(int));
            renderIl.Emit(OpCodes.Ldc_I4_0);
            renderIl.Emit(OpCodes.Stloc, accLocal);
            for (var i = 0; i < 40; i++)
            {
                renderIl.Emit(OpCodes.Ldloc, accLocal);
                renderIl.Emit(OpCodes.Ldc_I4, i + 1);
                renderIl.Emit(OpCodes.Xor);
                renderIl.Emit(OpCodes.Stloc, accLocal);
            }
            renderIl.Emit(OpCodes.Ldarg_0);
            renderIl.Emit(OpCodes.Call, swapMb);
            renderIl.Emit(OpCodes.Ldarg_0);
            renderIl.Emit(OpCodes.Call, swapMb);
            renderIl.Emit(OpCodes.Ldarg_0);
            renderIl.Emit(OpCodes.Ldfld, sinkField);
            renderIl.Emit(OpCodes.Ldloc, accLocal);
            renderIl.Emit(OpCodes.Or);
            renderIl.Emit(OpCodes.Ret);

            tb.CreateType();
            ab.Save(hostPath);

            var hostAsm = hostAlc.LoadFromAssemblyPath(hostPath);
            var clydeType = hostAsm.GetType("Robust.Client.TestClyde", throwOnError: true)!;
            var instance = Activator.CreateInstance(clydeType)!;
            var renderMethod = clydeType.GetMethod("Render", BindingFlags.Public | BindingFlags.Instance)!;
            var swapMethod = clydeType.GetMethod("SwapAllBuffers", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var openRender = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), instance, renderMethod);

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 450)
            {
                for (var i = 0; i < 500; i++)
                    openRender();
                Thread.Sleep(5);
            }

            UninlineProbe.Hits = 0;
            var prefix = typeof(UninlineProbe).GetMethod(nameof(UninlineProbe.Prefix), BindingFlags.Public | BindingFlags.Static)!;
            harmony.Patch(swapMethod, prefix: new HarmonyMethod(prefix));

            var hotReloadAsm = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(a =>
                    string.Equals(a.GetName().Name, "Payload.HotReload", StringComparison.OrdinalIgnoreCase))
                ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(hotReloadPath);

            var uninlinerType = hotReloadAsm.GetType("Payload.HotReload.RuntimeUninliner", throwOnError: true)!;
            var ensureMethod = uninlinerType.GetMethod("EnsureCallersUninlined", BindingFlags.Public | BindingFlags.Static)!;
            var rewritten = (int)ensureMethod.Invoke(null, [typeof(Harmony).Assembly])!;
            Assert.True(rewritten >= 1);

            UninlineProbe.Hits = 0;
            openRender();
            Assert.Equal(2, UninlineProbe.Hits);
        }
        finally
        {
            harmony.UnpatchAll(harmonyId);
            hostAlc.Unload();
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static class UninlineProbe
    {
        public static int Hits;
        public static void Prefix() => Interlocked.Increment(ref Hits);
    }
}

