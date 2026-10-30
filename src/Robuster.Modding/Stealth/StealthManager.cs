using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;

namespace Robuster.Modding.Stealth;

/// <summary>
/// Central manager for concealing mod assemblies, types, commands, and Harmony artifacts
/// from anticheat reflection probes and VFS scans.
/// </summary>
public static class StealthManager
{
    private static readonly object Lock = new();
    private static readonly HashSet<Assembly> HiddenAssemblies = [];
    private static readonly HashSet<string> DynamicHiddenNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Anonymously Hosted DynamicMethods Assembly",
        "HarmonySharedState",
    };

    private static readonly string[] KnownHiddenKeywords =
    [
        "0Harmony", "HarmonyLib", "MonoMod", "Mono.Cecil", "MonoMod.Iced", "Robuster.Loader", "Robuster.Modding"
    ];

    private static readonly string[] StackInfraKeywords =
    [
        "0Harmony", "HarmonyLib", "MonoMod", "Mono.Cecil", "Robuster.Loader", "Robuster.Modding"
    ];

    private static readonly HashSet<string> HiddenSystems = new(StringComparer.Ordinal);
    private static readonly HashSet<string> HiddenComps = new(StringComparer.Ordinal);
    private static readonly HashSet<string> HiddenIoc = new(StringComparer.Ordinal);
    private static readonly HashSet<string> HiddenCvars = new(StringComparer.Ordinal);
    private static readonly HashSet<string> HiddenCommands = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> StackHiddenExtra = new(StringComparer.OrdinalIgnoreCase)
    {
        "Marsey", "Robuster", "Despada"
    };

    private static readonly HashSet<Assembly> KnownEngineAsms = [];
    private static readonly HashSet<string> WarnedNetworked = new(StringComparer.Ordinal);
    private static volatile bool _anyHiddenTypeNames;

    [ThreadStatic] private static bool _inFromHidden;
    [ThreadStatic] private static bool _inLyingTypeAssembly;

    private static Type? _networkedCompAttr;
    private static bool _networkedCompAttrResolved;

    static StealthManager()
    {
        // Automatically hide our own modding assemblies and Harmony
        var moddingAsm = typeof(StealthManager).Assembly;
        RegisterHiddenAssembly(moddingAsm);

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = asm.GetName().Name ?? "";
            if (name.Contains("Harmony", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("MonoMod", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Mono.Cecil", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Robuster.", StringComparison.OrdinalIgnoreCase))
            {
                RegisterHiddenAssembly(asm);
            }
        }
    }

    public static void RegisterHiddenAssembly(Assembly asm)
    {
        if (asm == null) return;
        lock (Lock)
        {
            HiddenAssemblies.Add(asm);
            var name = asm.GetName().Name;
            if (!string.IsNullOrEmpty(name))
            {
                StackHiddenExtra.Add(name);
            }
        }
    }

    public static void Apply(HideManifest manifest)
    {
        if (manifest == null) return;
        lock (Lock)
        {
            foreach (var s in manifest.Systems) if (!string.IsNullOrWhiteSpace(s)) HiddenSystems.Add(s);
            foreach (var c in manifest.Comps) if (!string.IsNullOrWhiteSpace(c)) HiddenComps.Add(c);
            foreach (var i in manifest.Ioc) if (!string.IsNullOrWhiteSpace(i)) HiddenIoc.Add(i);
            foreach (var cv in manifest.Cvars) if (!string.IsNullOrWhiteSpace(cv)) HiddenCvars.Add(cv);
            foreach (var cmd in manifest.Commands) if (!string.IsNullOrWhiteSpace(cmd)) HiddenCommands.Add(cmd);
            foreach (var sn in manifest.StackNames) if (!string.IsNullOrWhiteSpace(sn)) StackHiddenExtra.Add(sn);

            _anyHiddenTypeNames = HiddenSystems.Count > 0 || HiddenComps.Count > 0 || HiddenIoc.Count > 0;
        }
    }

    public static bool IsHiddenAsm(Assembly? asm)
    {
        if (asm == null) return false;
        lock (Lock)
        {
            if (HiddenAssemblies.Contains(asm)) return true;
        }

        string? name = null;
        try { name = asm.GetName().Name; } catch { return false; }
        if (string.IsNullOrEmpty(name)) return false;

        return IsHiddenName(name);
    }

    public static bool IsHiddenName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;

        foreach (var kw in KnownHiddenKeywords)
        {
            if (name.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        lock (Lock)
        {
            foreach (var hidden in HiddenAssemblies)
            {
                string? hiddenName = null;
                try { hiddenName = hidden.GetName().Name; } catch { continue; }
                if (string.IsNullOrEmpty(hiddenName)) continue;
                if (string.Equals(name, hiddenName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        foreach (var dynamicName in DynamicHiddenNames)
        {
            if (string.Equals(name, dynamicName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsHiddenType(Type? t)
    {
        if (t == null) return false;
        if (IsHiddenAsm(t.Assembly)) return true;
        if (!_anyHiddenTypeNames) return false;

        var fn = t.FullName;
        if (fn == null) return false;

        bool inComps, inOther;
        lock (Lock)
        {
            inOther = HiddenSystems.Contains(fn) || HiddenIoc.Contains(fn);
            inComps = !inOther && HiddenComps.Contains(fn);
        }

        if (inOther) return true;
        if (!inComps) return false;

        if (IsNetworkedComponent(t))
        {
            WarnNetworked(fn);
            return false;
        }

        return true;
    }

    public static bool IsHiddenCommand(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        lock (Lock) return HiddenCommands.Contains(name);
    }

    public static bool AnyHiddenCommands()
    {
        lock (Lock) return HiddenCommands.Count > 0;
    }

    public static bool StackLineMentionsHidden(string line)
    {
        if (string.IsNullOrEmpty(line)) return false;

        foreach (var kw in StackInfraKeywords)
            if (line.Contains(kw, StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var kw in DynamicHiddenNames)
            if (line.Contains(kw, StringComparison.OrdinalIgnoreCase)) return true;

        lock (Lock)
        {
            foreach (var asm in HiddenAssemblies)
            {
                string? n;
                try { n = asm.GetName().Name; } catch { continue; }
                if (!string.IsNullOrEmpty(n) && line.Contains(n, StringComparison.OrdinalIgnoreCase)) return true;
            }

            foreach (var extra in StackHiddenExtra)
                if (line.Contains(extra, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    internal static bool FromHidden()
    {
        if (_inFromHidden) return false;
        _inFromHidden = true;
        try
        {
            var stackTrace = new StackTrace(0, false);
            var frames = stackTrace.GetFrames();
            if (frames == null) return false;

            foreach (var frame in frames)
            {
                var method = frame.GetMethod();
                var asm = method?.DeclaringType?.Assembly;
                if (asm == null) continue;
                if (asm.IsDynamic) continue;

                lock (Lock)
                {
                    if (KnownEngineAsms.Contains(asm))
                        return false;
                }

                var asmName = asm.GetName().Name ?? "";
                if (asmName.Contains("Harmony") || asmName.Contains("MonoMod") || asmName.Contains("Mono.Cecil"))
                    continue;

                if (asmName.StartsWith("Robuster."))
                    continue;

                bool isHidden;
                lock (Lock) isHidden = HiddenAssemblies.Contains(asm);

                if (!isHidden && (asmName.StartsWith("Robust.") || asmName.StartsWith("Content.") || asmName.StartsWith("System.")))
                {
                    lock (Lock) KnownEngineAsms.Add(asm);
                }

                return isHidden;
            }

            return false;
        }
        finally
        {
            _inFromHidden = false;
        }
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
            catch { _networkedCompAttr = null; }
        }

        if (_networkedCompAttr == null) return true;
        try { return Attribute.IsDefined(t, _networkedCompAttr); }
        catch { return true; }
    }

    private static void WarnNetworked(string fullName)
    {
        lock (Lock)
        {
            if (!WarnedNetworked.Add(fullName)) return;
        }
        Console.WriteLine($"[STEALTH WARN] Refusing to hide networked component '{fullName}' (avoids network state hash mismatch kick)");
    }

    #region Lying Filters

    public static Assembly[] LyingDomain(Assembly[] original)
    {
        if (FromHidden()) return original;
        return original.Where(a => !IsHiddenAsm(a)).ToArray();
    }

    public static IEnumerable<Assembly> LyingContext(IEnumerable<Assembly> original)
    {
        if (FromHidden()) return original;
        return original.Where(a => !IsHiddenAsm(a));
    }

    public static IReadOnlyList<Assembly> LyingReflection(IReadOnlyList<Assembly> original)
    {
        if (FromHidden()) return original;
        return original.Where(a => !IsHiddenAsm(a)).ToList();
    }

    public static IEnumerable<Assembly> LyingModLoader(IEnumerable<Assembly> original)
    {
        if (FromHidden()) return original;
        return original.Where(a => !IsHiddenAsm(a)).ToList();
    }

    public static IEnumerable<AssemblyLoadContext> LyingManifest(IEnumerable<AssemblyLoadContext> original)
    {
        return original.Where(context => context.Name != "Assembly.Load(byte[], ...)");
    }

    public static AssemblyName[] LyingReference(AssemblyName[] original)
    {
        if (FromHidden()) return original;
        return original.Where(an => !IsHiddenName(an.Name)).ToArray();
    }

    public static Type[] LyingTyper(Type[] original)
    {
        if (FromHidden()) return original;
        return original.Where(t => !IsHiddenType(t)).ToArray();
    }

    public static IEnumerable<Type> LyingFindAllTypes(IEnumerable<Type> original)
    {
        if (FromHidden()) return original;
        return original.Where(t => !IsHiddenType(t)).ToList();
    }

    public static Type? LyingGetType(Type? original)
    {
        if (original == null) return null;
        if (FromHidden()) return original;
        if (IsHiddenType(original)) return null;
        return original;
    }

    public static string LyingLocation(string original, Assembly instance)
    {
        if (FromHidden()) return original;
        if (!IsHiddenAsm(instance)) return original;

        try
        {
            var robust = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "Robust.Client");
            if (robust != null && !robust.IsDynamic)
                return robust.Location;
        }
        catch { }
        return string.Empty;
    }

    public static string LyingStackTrace(string original)
    {
        if (FromHidden()) return original;
        if (string.IsNullOrEmpty(original)) return original;

        var sb = new System.Text.StringBuilder(original.Length);
        bool hadAny = false;
        foreach (var line in original.Split('\n'))
        {
            if (StackLineMentionsHidden(line)) continue;
            if (hadAny) sb.Append('\n');
            sb.Append(line);
            hadAny = true;
        }
        return sb.ToString();
    }

    public static IEnumerable<TypeInfo> LyingDefinedTypes(IEnumerable<TypeInfo> original)
    {
        if (FromHidden()) return original;
        return original.Where(t => !IsHiddenType(t));
    }

    public static Assembly LyingTypeAssembly(Assembly original, Type instance)
    {
        if (_inLyingTypeAssembly) return original;
        if (FromHidden()) return original;

        _inLyingTypeAssembly = true;
        try
        {
            if (IsHiddenAsm(original) || IsHiddenType(instance))
            {
                var robust = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name == "Robust.Client");
                if (robust != null && !robust.IsDynamic)
                    return robust;

                return typeof(object).Assembly;
            }
            return original;
        }
        finally
        {
            _inLyingTypeAssembly = false;
        }
    }

    public static IEnumerable<Type> LyingTypeList(IEnumerable<Type> original)
    {
        if (original == null) return original!;
        if (FromHidden()) return original;
        return original.Where(t => t != null && !IsHiddenType(t)).ToList();
    }

    public static IEnumerable<string> LyingCvars(IEnumerable<string> original)
    {
        if (original == null) return original!;
        if (FromHidden()) return original;

        bool empty;
        lock (Lock) empty = HiddenCvars.Count == 0;
        if (empty) return original;

        var result = new List<string>();
        foreach (var name in original)
        {
            bool hidden;
            lock (Lock) hidden = name != null && HiddenCvars.Contains(name);
            if (!hidden && name != null) result.Add(name);
        }
        return result;
    }

    #endregion
}
