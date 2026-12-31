using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Robust.LoaderApi;
using Robuster.Loader.FileApi;
using Robuster.Loader.Modding;

namespace Robuster.Loader;

internal class Program
{
    private const string RobustAssemblyName = "Robust.Client";

    private readonly string[] _engineArgs;
    private readonly string _engineBasePath;
    private readonly bool _useFileSystem;
    private readonly IFileApi _fileApi;
    private readonly string? _prefix;

    private Program(string robustPath, string[] engineArgs)
    {
        _engineArgs = engineArgs;
        _engineBasePath = robustPath;
        _useFileSystem = Directory.Exists(robustPath);

        AssemblyLoadContext.Default.Resolving += LoadContextOnResolving;
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += LoadContextOnResolvingUnmanaged;

        _prefix = RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            ? "Space Station 14.app/Contents/Resources/"
            : null;

        if (_useFileSystem)
        {
            _fileApi = new DirectoryFileApi(robustPath, _prefix);
        }
        else
        {
            var zipArchive = new ZipArchive(File.OpenRead(robustPath), ZipArchiveMode.Read);
            _fileApi = new ZipFileApi(zipArchive, _prefix);
        }
    }

    private IntPtr LoadContextOnResolvingUnmanaged(Assembly assembly, string unmanaged)
    {
        var ourDir = Path.GetDirectoryName(typeof(Program).Assembly.Location) ?? "";
        var cleanName = Path.GetFileNameWithoutExtension(unmanaged);
        var withoutLib = cleanName.StartsWith("lib", StringComparison.OrdinalIgnoreCase) ? cleanName[3..] : null;

        var candidates = new List<string> { unmanaged, cleanName, $"{cleanName}.dll" };
        if (withoutLib != null)
        {
            candidates.Add(withoutLib);
            candidates.Add($"{withoutLib}.dll");
        }
        else
        {
            candidates.Add($"lib{cleanName}");
            candidates.Add($"lib{cleanName}.dll");
        }
        if (cleanName.Equals("freetype", StringComparison.OrdinalIgnoreCase) || cleanName.Equals("libfreetype", StringComparison.OrdinalIgnoreCase))
            candidates.Add("freetype6.dll");
        if (cleanName.Equals("openal", StringComparison.OrdinalIgnoreCase) || cleanName.Equals("libopenal", StringComparison.OrdinalIgnoreCase))
            candidates.Add("OpenAL32.dll");

        if (!OperatingSystem.IsWindows())
        {
            var bare = withoutLib ?? cleanName;
            foreach (var name in new[] { $"lib{bare}.so", $"lib{bare}.so.1", $"{bare}.so", $"{bare}.so.1", $"lib{bare}.dylib", $"{bare}.dylib" })
                candidates.Add(name);
        }

        var distinct = candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var candidate in distinct)
        {
            var fullPath = Path.Combine(ourDir, candidate);
            if (File.Exists(fullPath) && NativeLibrary.TryLoad(fullPath, out var handle))
                return handle;
        }

        foreach (var candidate in distinct)
        {
            if (_fileApi == null || !_fileApi.TryOpen(candidate, out var stream)) continue;
            var extracted = ExtractNative(stream, candidate);
            if (extracted != null && NativeLibrary.TryLoad(extracted, out var handle))
                return handle;
        }

        return IntPtr.Zero;
    }

    private static string? ExtractNative(Stream stream, string candidate)
    {
        try
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16];
            var dir = Path.Combine(Path.GetTempPath(), "robuster-native", hash);
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, Path.GetFileName(candidate));
            if (!File.Exists(target)) File.WriteAllBytes(target, bytes);
            return target;
        }
        catch
        {
            return null;
        }
        finally
        {
            stream.Dispose();
        }
    }

    private Assembly? LoadContextOnResolving(AssemblyLoadContext context, AssemblyName name)
    {
        Console.WriteLine($"[LOADER RESOLVE] Resolving '{name.Name}'");
        return TryOpenAssembly(name.Name!, out var assembly) ? assembly : null;
    }

    private bool TryOpenAssembly(string name, [NotNullWhen(true)] out Assembly? assembly)
    {
        if (!TryOpenAssemblyStream(name, out var asm, out var pdb))
        {
            Console.WriteLine($"[LOADER RESOLVE] Assembly '{name}' not found in fileApi");
            assembly = null;
            return false;
        }

        assembly = AssemblyLoadContext.Default.LoadFromStream(asm, pdb);
        Console.WriteLine($"[LOADER RESOLVE] Assembly '{name}' successfully loaded into ALC");
        return true;
    }

    private bool TryOpenAssemblyStream(string name, [NotNullWhen(true)] out Stream? asm, out Stream? pdb)
    {
        asm = null;
        pdb = null;

        var dllPath = _prefix != null ? $"{_prefix}{name}.dll" : $"{name}.dll";
        if (!_fileApi.TryOpen(dllPath, out asm))
            return false;

        var pdbPath = _prefix != null ? $"{_prefix}{name}.pdb" : $"{name}.pdb";
        _fileApi.TryOpen(pdbPath, out pdb);
        return true;
    }

    private bool Run()
    {
        Console.WriteLine("[LOADER] Step 1: Open Robust.Client.dll");
        if (!TryOpenAssembly(RobustAssemblyName, out var clientAssembly))
        {
            Console.WriteLine("Unable to locate Robust.Client.dll in engine build!");
            return false;
        }

        Console.WriteLine("[LOADER] Step 2: TryGetLoader");
        if (!TryGetLoader(clientAssembly, out var loader))
            return false;

        Console.WriteLine("[LOADER] Step 3: SQLitePCL Init");
        SQLitePCL.Batteries_V2.Init();

        var configPath = Environment.GetEnvironmentVariable("ROBUSTER_CONFIG_PATH");
        if (!string.IsNullOrEmpty(configPath) && File.Exists(configPath))
        {
            var hasActivePayloads = ConfigureLoggingFromManifest(configPath);
            if (hasActivePayloads)
            {
                Console.WriteLine("[LOADER] Step 4a: GameController lock (before Harmony)");
                EarlyEngineLock.SealController(clientAssembly);
                Console.WriteLine("[LOADER] Step 4b: ModHost attach");
                EarlyEngineLock.ThenAttach(clientAssembly);
            }
            else
            {
                Robuster.Modding.Stealth.EnvironmentScrubber.Consume("ROBUSTER_CONFIG_PATH");
            }
        }

        Console.WriteLine("[LOADER] Step 5: Mount ContentApi");
        var launcher = Environment.GetEnvironmentVariable("SS14_LAUNCHER_PATH");
        var redialApi = launcher != null ? new RedialApi(launcher) : null;

        IFileApi? overlayApi = null;
        ZipArchive? overlayArchive = null;

        var overlayZip = Environment.GetEnvironmentVariable("SS14_LOADER_OVERLAY_ZIP");
        var contentDb = Environment.GetEnvironmentVariable("SS14_LOADER_CONTENT_DB");
        var contentVersion = Environment.GetEnvironmentVariable("SS14_LOADER_CONTENT_VERSION");
        Console.WriteLine($"[LOADER] contentDb={contentDb}, version={contentVersion}");

        ContentDbFileApi? contentApi = null;
        if (!string.IsNullOrEmpty(overlayZip) && File.Exists(overlayZip))
        {
            overlayArchive = new ZipArchive(File.OpenRead(overlayZip), ZipArchiveMode.Read);
            overlayApi = new ZipFileApi(overlayArchive, _prefix);
        }
        else if (!string.IsNullOrEmpty(contentDb) && !string.IsNullOrEmpty(contentVersion))
        {
            Console.WriteLine("[LOADER] Initializing ContentDbFileApi...");
            contentApi = new ContentDbFileApi(contentDb, long.Parse(contentVersion));
            Console.WriteLine("[LOADER] ContentDbFileApi initialized.");
        }

        IEnumerable<ApiMount>? extraMounts = null;
        if (overlayApi != null || contentApi != null)
            extraMounts = [new ApiMount(overlayApi ?? (IFileApi)contentApi!, "/")];

        var args = new MainArgs(_engineArgs, _fileApi, redialApi, extraMounts);

        try
        {
            Console.WriteLine("[LOADER] Step 6: Calling loader.Main(args)...");
            loader.Main(args);
            Console.WriteLine("[LOADER] loader.Main finished.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[LOADER ERROR] Exception in loader.Main: {ex}");
            throw;
        }
        finally
        {
            contentApi?.Dispose();
            overlayArchive?.Dispose();
        }

        return true;
    }

    private static bool TryGetLoader(Assembly clientAssembly, [NotNullWhen(true)] out ILoaderEntryPoint? loader)
    {
        loader = null;
        var attrib = clientAssembly.GetCustomAttribute<LoaderEntryPointAttribute>();
        if (attrib == null)
        {
            Console.WriteLine("No LoaderEntryPointAttribute found on Robust.Client assembly!");
            return false;
        }

        var type = attrib.LoaderEntryPointType;
        if (!type.IsAssignableTo(typeof(ILoaderEntryPoint)))
        {
            Console.WriteLine($"Loader type '{type}' does not implement ILoaderEntryPoint!");
            return false;
        }

        loader = (ILoaderEntryPoint)Activator.CreateInstance(type)!;
        return true;
    }

    [STAThread]
    internal static int Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("Usage: Robuster.Loader <robustPath> <signature> <publicKey> [engineArgs...]");
            return 1;
        }

        var program = new Program(args[0], args[3..]);
        return program.Run() ? 0 : 1;
    }

    private static bool ConfigureLoggingFromManifest(string configPath)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(configPath));
            var root = doc.RootElement;

            if (root.TryGetProperty("logging", out var logging))
            {
                var enabled = logging.TryGetProperty("enabled", out var enProp) && enProp.GetBoolean();
                var debug = logging.TryGetProperty("debug", out var dbgProp) && dbgProp.GetBoolean();
                var trace = logging.TryGetProperty("trace", out var trcProp) && trcProp.GetBoolean();
                Robuster.Modding.RobusterLogSettings.Configure(enabled, debug, trace);
            }

            var hasMods = root.TryGetProperty("mods", out var modsProp) && modsProp.GetArrayLength() > 0;
            var hasPacks = root.TryGetProperty("resource_packs", out var packsProp) && packsProp.GetArrayLength() > 0;
            var hasHwid = root.TryGetProperty("hwid", out var hwidProp)
                          && hwidProp.TryGetProperty("enabled", out var hwidEnabled)
                          && hwidEnabled.GetBoolean();
            return hasMods || hasPacks || hasHwid;
        }
        catch
        {
            return true;
        }
    }
}
