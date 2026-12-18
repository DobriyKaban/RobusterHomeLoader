using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;

namespace Robuster.Modding.Stealth;

public sealed record StealthMetricsSnapshot(
    int HiddenAssemblies,
    int CloakedTypes,
    long TypeProbesBlocked,
    long LocationProbesBlocked,
    long StackTracesScrubbed,
    long TypeAssembliesSpoofed,
    long ContentFilesFiltered,
    long EnvProbesBlocked);

public static class StealthManager
{
    private static readonly IRobusterLogger Logger = RobusterLog.ForContext("Stealth");
    private static readonly ConcurrentDictionary<Assembly, byte> HiddenAssemblies = new();
    private static readonly ConcurrentDictionary<string, byte> HiddenAssemblyNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<Assembly, byte> KnownEngineAsms = new();

    private static readonly ConcurrentDictionary<string, byte> HiddenSystems = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> HiddenComps = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> HiddenIoc = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> HiddenCvars = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> HiddenCommands = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> HiddenTypePrefixes = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> StackHiddenExtra = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> WarnedNetworked = new(StringComparer.Ordinal);

    private static readonly string[] DynamicHiddenNames =
    [
        "Anonymously Hosted DynamicMethods Assembly",
        "HarmonySharedState"
    ];

    private static readonly string[] KnownHiddenKeywords =
    [
        "0Harmony",
        "HarmonyLib",
        "MonoMod",
        "Mono.Cecil",
        "MonoMod.Iced",
        "Robuster.Loader",
        "Robuster.Modding",
        "Payload.HotReload"
    ];

    private static readonly string[] StackInfraKeywords =
    [
        "0Harmony",
        "HarmonyLib",
        "MonoMod",
        "Mono.Cecil",
        "Robuster.Loader",
        "Robuster.Modding",
        "Payload.HotReload"
    ];

    private static readonly string[] AlwaysHiddenTypeNames =
    [
        "MarseyPatch",
        "SubverterPatch",
        "MarseyEntry",
        "Sedition"
    ];

    private static readonly ConcurrentDictionary<string, byte> AutoCloakDirectories = new(StringComparer.OrdinalIgnoreCase);
    private static int _autoCloakHooked;

    private static volatile bool _anyHiddenTypeRules;
    private static int _level = (int)StealthLevel.Strict;

    private static Type? _networkedCompAttr;
    private static volatile bool _networkedCompAttrResolved;

    private static long _typeProbesBlocked;
    private static long _locationProbesBlocked;
    private static long _stackTracesScrubbed;
    private static long _typeAssembliesSpoofed;
    private static long _contentFilesFiltered;
    private static long _envProbesBlocked;

    [ThreadStatic] private static bool _inFromHidden;
    [ThreadStatic] private static bool _inLyingTypeAssembly;
    [ThreadStatic] private static bool _forceEngineView;
    [ThreadStatic] private static bool _forceHiddenView;

    public static StealthLevel Level
    {
        get => (StealthLevel)Volatile.Read(ref _level);
        set => Volatile.Write(ref _level, (int)value);
    }

    static StealthManager()
    {
        StackHiddenExtra.TryAdd("Marsey", 0);
        StackHiddenExtra.TryAdd("Robuster", 0);
        StackHiddenExtra.TryAdd("Despada", 0);
        StackHiddenExtra.TryAdd("Subverter", 0);
        StackHiddenExtra.TryAdd("Sedition", 0);

        RegisterHiddenAssembly(typeof(StealthManager).Assembly);

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = asm.GetName().Name ?? "";
            if (IsBuiltInInfrastructureName(name))
                RegisterHiddenAssembly(asm);
        }
    }

    public static void RegisterInfrastructureAssemblies()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = asm.GetName().Name ?? "";
            if (IsBuiltInInfrastructureName(name))
                RegisterHiddenAssembly(asm);
        }
    }

    public static void RegisterHiddenAssembly(Assembly? asm)
    {
        if (asm == null) return;
        if (!HiddenAssemblies.TryAdd(asm, 0)) return;

        KnownEngineAsms.TryRemove(asm, out _);

        string? name = null;
        try { name = asm.GetName().Name; } catch { }
        if (!string.IsNullOrEmpty(name))
        {
            HiddenAssemblyNames.TryAdd(name, 0);
            StackHiddenExtra.TryAdd(name, 0);
        }

        TypeCloak.CloakAssemblyTypes(asm);
    }

    public static void RegisterHiddenCVar(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name))
            HiddenCvars.TryAdd(name.Trim(), 0);
    }

    public static void EnableAutoCloakForDirectories(IEnumerable<string> directories)
    {
        foreach (var dir in directories)
        {
            if (!string.IsNullOrWhiteSpace(dir))
                AutoCloakDirectories.TryAdd(Path.GetFullPath(dir), 0);
        }

        if (Interlocked.Exchange(ref _autoCloakHooked, 1) != 0)
            return;

        AppDomain.CurrentDomain.AssemblyLoad += (_, args) => TryAutoCloakLoadedAssembly(args.LoadedAssembly);
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            TryAutoCloakLoadedAssembly(asm);
    }

    private static void TryAutoCloakLoadedAssembly(Assembly? asm)
    {
        if (asm == null || asm.IsDynamic) return;
        string? location = null;
        try { location = asm.Location; } catch { }
        if (string.IsNullOrEmpty(location)) return;

        var fullLocation = Path.GetFullPath(location);
        foreach (var dir in AutoCloakDirectories.Keys)
        {
            if (fullLocation.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
            {
                RegisterHiddenAssembly(asm);
                SeditionBridge.Bind(asm);
                return;
            }
        }
    }

    public static void Apply(HideManifest? manifest)
    {
        if (manifest == null) return;

        foreach (var s in manifest.Systems)
            if (!string.IsNullOrWhiteSpace(s)) HiddenSystems.TryAdd(s.Trim(), 0);

        foreach (var c in manifest.Comps)
            if (!string.IsNullOrWhiteSpace(c)) HiddenComps.TryAdd(c.Trim(), 0);

        foreach (var i in manifest.Ioc)
            if (!string.IsNullOrWhiteSpace(i)) HiddenIoc.TryAdd(i.Trim(), 0);

        foreach (var cv in manifest.Cvars)
            if (!string.IsNullOrWhiteSpace(cv)) HiddenCvars.TryAdd(cv.Trim(), 0);

        foreach (var cmd in manifest.Commands)
            if (!string.IsNullOrWhiteSpace(cmd)) HiddenCommands.TryAdd(cmd.Trim(), 0);

        foreach (var sn in manifest.StackNames)
            if (!string.IsNullOrWhiteSpace(sn)) StackHiddenExtra.TryAdd(sn.Trim(), 0);

        foreach (var tp in manifest.TypePrefixes)
        {
            if (string.IsNullOrWhiteSpace(tp)) continue;
            var trimmed = tp.Trim();
            HiddenTypePrefixes.TryAdd(trimmed, 0);
            TypeCloak.CloakNamespacePrefix(trimmed);
        }

        foreach (var an in manifest.AssemblyNames)
        {
            if (string.IsNullOrWhiteSpace(an)) continue;
            var trimmed = an.Trim();
            HiddenAssemblyNames.TryAdd(trimmed, 0);
            StackHiddenExtra.TryAdd(trimmed, 0);
        }

        EnvironmentScrubber.RegisterProtected(manifest.EnvVars);

        _anyHiddenTypeRules = !HiddenSystems.IsEmpty || !HiddenComps.IsEmpty ||
                              !HiddenIoc.IsEmpty || !HiddenTypePrefixes.IsEmpty;
    }

    public static IReadOnlyCollection<Assembly> GetHiddenAssemblies() => HiddenAssemblies.Keys.ToArray();

    public static IDisposable ForceEngineView() => new EngineViewScope();

    public static IDisposable ForceHiddenCallerView() => new HiddenCallerScope();

    public static bool IsEngineViewForced() => _forceEngineView;

    public static StealthMetricsSnapshot GetMetrics() => new(
        HiddenAssemblies.Count,
        TypeCloak.GetCloakedTypesSnapshot().Count,
        Interlocked.Read(ref _typeProbesBlocked),
        Interlocked.Read(ref _locationProbesBlocked),
        Interlocked.Read(ref _stackTracesScrubbed),
        Interlocked.Read(ref _typeAssembliesSpoofed),
        Interlocked.Read(ref _contentFilesFiltered),
        Interlocked.Read(ref _envProbesBlocked));

    public static void RecordContentFilesFiltered(int count)
    {
        if (count > 0)
            Interlocked.Add(ref _contentFilesFiltered, count);
    }

    public static bool IsHiddenAsm(Assembly? asm)
    {
        if (asm == null || Level == StealthLevel.Disabled) return false;
        if (HiddenAssemblies.ContainsKey(asm)) return true;

        string? name = null;
        try { name = asm.GetName().Name; } catch { return false; }
        if (string.IsNullOrEmpty(name)) return false;

        return IsHiddenName(name);
    }

    public static bool IsHiddenName(string? name)
    {
        if (string.IsNullOrEmpty(name) || Level == StealthLevel.Disabled) return false;

        foreach (var kw in KnownHiddenKeywords)
        {
            if (name.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (HiddenAssemblyNames.ContainsKey(name))
            return true;

        foreach (var dynamicName in DynamicHiddenNames)
        {
            if (string.Equals(name, dynamicName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsHiddenType(Type? type)
    {
        if (type == null || Level == StealthLevel.Disabled) return false;
        if (IsAlwaysHiddenTypeName(type.Name)) return true;
        if (IsHiddenAsm(type.Assembly)) return true;
        if (Level >= StealthLevel.Standard && TypeCloak.IsCloaked(type)) return true;
        if (!_anyHiddenTypeRules) return false;

        var fullName = type.FullName;
        if (fullName == null) return false;

        if (HiddenSystems.ContainsKey(fullName) || HiddenIoc.ContainsKey(fullName))
            return true;

        foreach (var prefix in HiddenTypePrefixes.Keys)
        {
            if (fullName.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        if (!HiddenComps.ContainsKey(fullName))
            return false;

        if (IsNetworkedComponent(type))
        {
            WarnNetworked(fullName);
            return false;
        }

        return true;
    }

    public static bool IsHiddenCommand(string? name) =>
        Level != StealthLevel.Disabled && !string.IsNullOrEmpty(name) && HiddenCommands.ContainsKey(name);

    public static bool AnyHiddenCommands() =>
        Level != StealthLevel.Disabled && !HiddenCommands.IsEmpty;

    public static bool StackLineMentionsHidden(string line)
    {
        if (string.IsNullOrEmpty(line)) return false;

        foreach (var kw in StackInfraKeywords)
            if (line.Contains(kw, StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var kw in DynamicHiddenNames)
            if (line.Contains(kw, StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var name in HiddenAssemblyNames.Keys)
            if (line.Contains(name, StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var extra in StackHiddenExtra.Keys)
            if (line.Contains(extra, StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }

    internal static bool FromHidden()
    {
        if (_forceHiddenView) return true;
        if (_forceEngineView || _inFromHidden) return false;

        _inFromHidden = true;
        try
        {
            var stackTrace = new StackTrace(1, false);
            var frames = stackTrace.GetFrames();
            if (frames == null) return false;

            var limit = Math.Min(32, frames.Length);
            for (var i = 0; i < limit; i++)
            {
                var method = frames[i].GetMethod();
                var declType = method?.DeclaringType;
                if (declType == null) continue;

                var asm = declType.Assembly;
                if (asm == null || asm.IsDynamic) continue;

                if (KnownEngineAsms.ContainsKey(asm))
                    return false;

                var asmName = asm.GetName().Name ?? "";
                if (IsInfrastructureOrRuntimeFrame(asmName))
                    continue;

                if (HiddenAssemblies.ContainsKey(asm) || HiddenAssemblyNames.ContainsKey(asmName))
                    return true;

                if (asmName.StartsWith("Content.", StringComparison.Ordinal))
                {
                    KnownEngineAsms.TryAdd(asm, 0);
                    return false;
                }

                if (asmName.StartsWith("Robust.", StringComparison.Ordinal))
                    continue;

                return false;
            }

            return false;
        }
        finally
        {
            _inFromHidden = false;
        }
    }

    private static bool IsInfrastructureOrRuntimeFrame(string asmName) =>
        string.IsNullOrEmpty(asmName) ||
        asmName.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) ||
        asmName.Equals("netstandard", StringComparison.OrdinalIgnoreCase) ||
        asmName.StartsWith("System.", StringComparison.Ordinal) ||
        asmName.StartsWith("Microsoft.", StringComparison.Ordinal) ||
        asmName.Contains("Harmony", StringComparison.OrdinalIgnoreCase) ||
        asmName.Contains("MonoMod", StringComparison.OrdinalIgnoreCase) ||
        asmName.Contains("Mono.Cecil", StringComparison.OrdinalIgnoreCase) ||
        asmName.StartsWith("Robuster.", StringComparison.OrdinalIgnoreCase) ||
        asmName.Equals("Payload.HotReload", StringComparison.OrdinalIgnoreCase);

    private static bool IsAlwaysHiddenTypeName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (var target in AlwaysHiddenTypeNames)
        {
            if (string.Equals(name, target, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool IsBuiltInInfrastructureName(string name) =>
        name.Contains("Harmony", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("MonoMod", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Mono.Cecil", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Robuster.", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Payload.HotReload", StringComparison.OrdinalIgnoreCase);

    internal static bool FromContentAssembly()
    {
        if (_forceEngineView) return true;
        var trace = new StackTrace(1, false);
        var frames = trace.GetFrames();
        if (frames == null) return false;

        foreach (var frame in frames)
        {
            var declType = frame.GetMethod()?.DeclaringType;
            if (declType == null) continue;
            var asmName = declType.Assembly.GetName().Name ?? "";
            if (asmName.StartsWith("Content.", StringComparison.Ordinal))
                return true;
            if (asmName.StartsWith("Robust.", StringComparison.Ordinal))
                return false;
        }
        return false;
    }

    public static bool ShouldFilterEntityComponent(object? component)
    {
        if (component == null || Level == StealthLevel.Disabled || FromHidden()) return false;
        return IsHiddenType(component.GetType());
    }

    public static IEnumerable<T> LyingComponents<T>(IEnumerable<T> original)
    {
        if (original == null) return original!;
        if (Level == StealthLevel.Disabled || FromHidden()) return original;
        return original.Where(c => c != null && !IsHiddenType(c.GetType())).ToList();
    }

    private static bool IsInternalReflectionCaller()
    {
        if (_forceEngineView) return false;

        var trace = new StackTrace(2, false);
        var frames = trace.GetFrames();
        if (frames == null) return false;

        var limit = Math.Min(10, frames.Length);
        for (var i = 0; i < limit; i++)
        {
            var declType = frames[i].GetMethod()?.DeclaringType;
            if (declType == null) continue;

            var asmName = declType.Assembly.GetName().Name ?? "";
            if (asmName.Contains("Harmony") || asmName.Contains("MonoMod") || asmName.Contains("Mono.Cecil"))
                return true;

            var fullName = declType.FullName;
            if (fullName != null &&
                (fullName.StartsWith("System.Reflection.", StringComparison.Ordinal) ||
                 fullName.StartsWith("System.RuntimeMethodHandle", StringComparison.Ordinal) ||
                 fullName.StartsWith("System.RuntimeType", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNetworkedComponent(Type t)
    {
        if (!_networkedCompAttrResolved)
        {
            _networkedCompAttrResolved = true;
            try
            {
                var shared = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name == "Robust.Shared");
                _networkedCompAttr = shared?.GetType("Robust.Shared.GameStates.NetworkedComponentAttribute");
            }
            catch
            {
                _networkedCompAttr = null;
            }
        }

        if (_networkedCompAttr == null) return true;
        try { return Attribute.IsDefined(t, _networkedCompAttr); }
        catch { return true; }
    }

    private static void WarnNetworked(string fullName)
    {
        if (!WarnedNetworked.TryAdd(fullName, 0)) return;
        Console.WriteLine($"[STEALTH WARN] Refusing to hide networked component '{fullName}' (avoids network state hash mismatch kick)");
    }

    private static IEnumerable<T> Lie<T>(IEnumerable<T> original, Func<T, bool> isHidden)
    {
        if (Level == StealthLevel.Disabled || FromHidden()) return original;
        return original.Where(item => !isHidden(item));
    }

    public static Assembly[] LyingDomain(Assembly[] original) =>
        Lie(original, IsHiddenAsm).ToArray();

    public static IEnumerable<Assembly> LyingContext(IEnumerable<Assembly> original) =>
        Lie(original, IsHiddenAsm);

    public static IReadOnlyList<Assembly> LyingReflection(IReadOnlyList<Assembly> original) =>
        Lie(original, IsHiddenAsm).ToList();

    public static IEnumerable<Assembly> LyingModLoader(IEnumerable<Assembly> original) =>
        Lie(original, IsHiddenAsm).ToList();

    public static IEnumerable<AssemblyLoadContext> LyingManifest(IEnumerable<AssemblyLoadContext> original)
    {
        if (Level == StealthLevel.Disabled || FromHidden()) return original;
        return original.Where(ctx => !IsHiddenLoadContext(ctx)).ToList();
    }

    private static bool IsHiddenLoadContext(AssemblyLoadContext context)
    {
        if (context == AssemblyLoadContext.Default) return false;

        var name = context.Name;
        if (name == "Assembly.Load(byte[], ...)" ||
            (!string.IsNullOrEmpty(name) && name.Contains("PayloadLoadContext", StringComparison.OrdinalIgnoreCase)))
            return true;

        try
        {
            var hasAny = false;
            foreach (var asm in context.Assemblies)
            {
                hasAny = true;
                if (!IsHiddenAsm(asm))
                    return false;
            }
            return hasAny;
        }
        catch
        {
            return false;
        }
    }

    public static AssemblyName[] LyingReference(AssemblyName[] original) =>
        Lie(original, an => IsHiddenName(an.Name)).ToArray();

    public static Type[] LyingTyper(Type[] original)
    {
        if (Level == StealthLevel.Disabled || original.Length == 0 || _inFromHidden) return original;

        var ownerAsm = original[0].Assembly;
        if (!_anyHiddenTypeRules && !IsHiddenAsm(ownerAsm) && !TypeCloak.HasAssemblyRules(ownerAsm))
            return original;

        if (FromHidden()) return original;

        if (TypeCloak.TryGetCachedTypes(ownerAsm, out var cached))
            return cached;

        var filtered = original.Where(t => !IsHiddenType(t)).ToArray();
        TypeCloak.StoreCachedTypes(ownerAsm, filtered);
        return filtered;
    }

    public static IEnumerable<Type> LyingFindAllTypes(IEnumerable<Type> original) =>
        Lie(original, IsHiddenType).ToList();

    public static Type? LyingGetType(Type? original)
    {
        if (original == null || Level == StealthLevel.Disabled || !IsHiddenType(original)) return original;
        if (FromHidden()) return original;

        Interlocked.Increment(ref _typeProbesBlocked);
        if (RobusterLogSettings.EnableTrace)
            Logger.Trace("Blocked Type.GetType probe for {Type}", original.FullName ?? original.Name);
        return null;
    }

    public static string LyingLocation(string original, Assembly instance)
    {
        if (Level < StealthLevel.Standard || !IsHiddenAsm(instance) || FromHidden()) return original;

        Interlocked.Increment(ref _locationProbesBlocked);
        if (RobusterLogSettings.EnableTrace)
            Logger.Trace("Spoofed Assembly.Location for {Assembly}", instance.GetName().Name ?? "?");
        try
        {
            var robust = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "Robust.Client");
            if (robust != null && !robust.IsDynamic)
                return robust.Location;
        }
        catch
        {
        }
        return string.Empty;
    }

    public static string LyingStackTrace(string original)
    {
        if (Level == StealthLevel.Disabled || string.IsNullOrEmpty(original)) return original;
        if (!StackLineMentionsHidden(original) || FromHidden()) return original;

        var sb = new StringBuilder(original.Length);
        var hadAny = false;
        var scrubbed = false;
        foreach (var line in original.Split('\n'))
        {
            if (StackLineMentionsHidden(line))
            {
                scrubbed = true;
                continue;
            }
            if (hadAny) sb.Append('\n');
            sb.Append(line);
            hadAny = true;
        }

        if (scrubbed)
            Interlocked.Increment(ref _stackTracesScrubbed);

        return sb.ToString();
    }

    public static IEnumerable<TypeInfo> LyingDefinedTypes(IEnumerable<TypeInfo> original) =>
        Lie(original, t => IsHiddenType(t));

    public static Assembly LyingTypeAssembly(Assembly original, Type instance)
    {
        if (Level < StealthLevel.Standard || _inLyingTypeAssembly || _inFromHidden || _forceHiddenView)
            return original;

        _inLyingTypeAssembly = true;
        try
        {
            if (!IsHiddenAsm(original) && !IsHiddenType(instance))
                return original;

            if (FromHidden() || IsInternalReflectionCaller())
                return original;

            Interlocked.Increment(ref _typeAssembliesSpoofed);
            if (RobusterLogSettings.EnableTrace)
                Logger.Trace("Spoofed Type.Assembly for {Type}", instance.FullName ?? instance.Name);
            var robust = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "Robust.Client");
            if (robust != null && !robust.IsDynamic)
                return robust;

            return typeof(object).Assembly;
        }
        finally
        {
            _inLyingTypeAssembly = false;
        }
    }

    public static IEnumerable<Type> LyingTypeList(IEnumerable<Type> original)
    {
        if (original == null) return original!;
        return Lie(original, t => t != null && IsHiddenType(t)).ToList();
    }

    public static IEnumerable<string> LyingCvars(IEnumerable<string> original)
    {
        if (original == null) return original!;
        if (Level == StealthLevel.Disabled || HiddenCvars.IsEmpty || FromHidden()) return original;

        var result = new List<string>();
        foreach (var name in original)
        {
            if (name != null && !HiddenCvars.ContainsKey(name))
                result.Add(name);
        }
        return result;
    }

    public static string? LyingEnvironmentVariable(string? original, string? variableName)
    {
        if (EnvironmentScrubber.IsConsuming || Level < StealthLevel.Standard || string.IsNullOrEmpty(original))
            return original;

        if (!EnvironmentScrubber.IsProtectedVariable(variableName) || FromHidden())
            return original;

        Interlocked.Increment(ref _envProbesBlocked);
        if (RobusterLogSettings.EnableTrace)
            Logger.Trace("Blocked Environment.GetEnvironmentVariable({Var})", variableName ?? "?");
        return null;
    }

    private sealed class EngineViewScope : IDisposable
    {
        private readonly bool _prev = _forceEngineView;
        public EngineViewScope() => _forceEngineView = true;
        public void Dispose() => _forceEngineView = _prev;
    }

    private sealed class HiddenCallerScope : IDisposable
    {
        private readonly bool _prev = _forceHiddenView;
        public HiddenCallerScope() => _forceHiddenView = true;
        public void Dispose() => _forceHiddenView = _prev;
    }
}
