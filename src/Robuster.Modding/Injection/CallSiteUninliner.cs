using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using Robuster.Modding.Stealth;

namespace Robuster.Modding.Injection;

public static class CallSiteUninliner
{
    private const int MaxInlineableILBytes = 180;
    private static readonly IRobusterLogger Logger = RobusterLog.ForContext(nameof(CallSiteUninliner));
    private static readonly ConcurrentDictionary<MethodInfo, MethodInfo?> BridgeCache = new();
    private static readonly ConcurrentDictionary<(nint Caller, nint Target), byte> PatchedEdges = new();
    private static readonly ConcurrentDictionary<MethodBase, Dictionary<MethodBase, MethodInfo>> CallerReplacements = new();
    private static readonly object BuildGate = new();

    private static DynamicHost? _nonCollectibleHost;
    private static DynamicHost? _collectibleHost;
    private static MethodInfo? _cachedTranspiler;
    private static int _bridgeSeq;

    private sealed class DynamicHost
    {
        public AssemblyBuilder Assembly { get; }
        public ModuleBuilder Module { get; }
        private readonly ConstructorInfo _ignoresAttrCtor;
        private readonly ConcurrentDictionary<string, byte> _ignored = new(StringComparer.OrdinalIgnoreCase);

        public DynamicHost(string name, AssemblyBuilderAccess access)
        {
            Assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), access);
            Module = Assembly.DefineDynamicModule("Main");
            var attrTb = Module.DefineType("System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute",
                TypeAttributes.NotPublic | TypeAttributes.Class, typeof(Attribute));
            var ctor = attrTb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]);
            var cil = ctor.GetILGenerator();
            cil.Emit(OpCodes.Ldarg_0);
            cil.Emit(OpCodes.Call, typeof(Attribute).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null)!);
            cil.Emit(OpCodes.Ret);
            attrTb.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(AttributeUsageAttribute).GetConstructor([typeof(AttributeTargets)])!,
                [AttributeTargets.Assembly],
                [typeof(AttributeUsageAttribute).GetProperty("AllowMultiple")!],
                [true]));
            _ignoresAttrCtor = attrTb.CreateType()!.GetConstructor([typeof(string)])!;
        }

        public void IgnoreAccessChecksTo(Assembly targetAsm)
        {
            var targetName = targetAsm.GetName().Name;
            if (!string.IsNullOrWhiteSpace(targetName) && _ignored.TryAdd(targetName, 1))
                Assembly.SetCustomAttribute(new CustomAttributeBuilder(_ignoresAttrCtor, [targetName]));
        }
    }

    public static int EnsureCallersUninlined(Harmony? harmony = null)
    {
        lock (BuildGate)
        {
            try
            {
                using var _ = StealthManager.ForceHiddenCallerView();
                return EnsureCallersUninlinedCore(harmony ?? new Harmony("robuster.callsite.uninline"));
            }
            catch (Exception ex)
            {
                Logger.Warning("CallSiteUninliner failed: {Message}", ex.Message);
                return 0;
            }
        }
    }

    public static int EnsureCallersUninlined(Assembly? harmonyAsm)
    {
        if (harmonyAsm == null)
            return EnsureCallersUninlined((Harmony?)null);

        if (harmonyAsm == typeof(Harmony).Assembly)
            return EnsureCallersUninlined((Harmony?)null);

        lock (BuildGate)
        {
            try
            {
                using var _ = StealthManager.ForceHiddenCallerView();
                var harmonyType = harmonyAsm.GetType("HarmonyLib.Harmony");
                var getAllPatched = harmonyType?.GetMethod("GetAllPatchedMethods", BindingFlags.Public | BindingFlags.Static);
                if (getAllPatched?.Invoke(null, null) is not IEnumerable<MethodBase> externalPatched)
                    return EnsureCallersUninlinedCore(new Harmony("robuster.callsite.uninline"));

                var merged = new HashSet<MethodBase>(Harmony.GetAllPatchedMethods());
                foreach (var m in externalPatched)
                    merged.Add(m);
                return EnsureCallersUninlinedForTargets(new Harmony("robuster.callsite.uninline"), merged);
            }
            catch (Exception ex)
            {
                Logger.Warning("CallSiteUninliner failed: {Message}", ex.Message);
                return 0;
            }
        }
    }

    private static int EnsureCallersUninlinedCore(Harmony harmony) =>
        EnsureCallersUninlinedForTargets(harmony, Harmony.GetAllPatchedMethods());

    private static int EnsureCallersUninlinedForTargets(Harmony harmony, IEnumerable<MethodBase> allPatched)
    {
        var smallTokens = new HashSet<int>();
        var smallTargets = new HashSet<MethodInfo>();
        foreach (var mb in allPatched)
        {
            if (mb is not MethodInfo mi) continue;
            if (mi.IsGenericMethod || mi.ContainsGenericParameters) continue;
            if ((mi.MethodImplementationFlags & MethodImplAttributes.NoInlining) != 0) continue;

            var declAsm = mi.DeclaringType?.Assembly.GetName().Name ?? string.Empty;
            if (!IsTargetGameAssembly(declAsm)) continue;

            var ilLen = mi.GetMethodBody()?.GetILAsByteArray()?.Length ?? 0;
            if (ilLen <= 0 || ilLen > MaxInlineableILBytes) continue;

            if (GetOrBuildBridge(mi) == null) continue;
            smallTokens.Add(mi.MetadataToken);
            smallTargets.Add(mi);
        }

        if (smallTargets.Count == 0) return 0;

        var callerMap = new Dictionary<MethodBase, Dictionary<MethodInfo, MethodInfo>>();
        var loadedGameAssemblies = AssemblyLoadContext.All
            .SelectMany(alc => alc.Assemblies)
            .Distinct()
            .Where(a => !a.IsDynamic && IsTargetGameAssembly(a.GetName().Name ?? string.Empty))
            .ToArray();

        foreach (var asm in loadedGameAssemblies)
        {
            Type[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
            }

            foreach (var type in types)
            {
                if (type.IsGenericTypeDefinition) continue;
                var typeGenArgs = type.IsGenericType ? type.GetGenericArguments() : null;

                foreach (var caller in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (caller.IsGenericMethodDefinition || caller.ContainsGenericParameters) continue;
                    var il = caller.GetMethodBody()?.GetILAsByteArray();
                    if (il == null || il.Length < 5) continue;

                    for (var i = 0; i <= il.Length - 5; i++)
                    {
                        var op = il[i];
                        if (op != 0x28 && op != 0x6F) continue;
                        var token = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                        if (!smallTokens.Contains(token)) continue;

                        try
                        {
                            var resolved = caller.Module.ResolveMethod(token, typeGenArgs, null);
                            if (resolved is not MethodInfo targetMi || !smallTargets.Contains(targetMi)) continue;
                            if (caller == targetMi) continue;

                            var edge = (caller.MethodHandle.Value, targetMi.MethodHandle.Value);
                            if (PatchedEdges.ContainsKey(edge)) continue;

                            var bridge = GetOrBuildBridge(targetMi);
                            if (bridge == null) continue;

                            if (!callerMap.TryGetValue(caller, out var reps))
                            {
                                reps = [];
                                callerMap[caller] = reps;
                            }
                            reps[targetMi] = bridge;
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        if (callerMap.Count == 0) return 0;

        var transpilerMethod = GetOrBuildTranspilerMethod();
        var hmTranspiler = new HarmonyMethod(transpilerMethod);
        var patchedCount = 0;

        foreach (var (caller, reps) in callerMap)
        {
            try
            {
                var repDict = CallerReplacements.GetOrAdd(caller, _ => new Dictionary<MethodBase, MethodInfo>());
                foreach (var kv in reps)
                    repDict[kv.Key] = kv.Value;

                harmony.Patch(caller, transpiler: hmTranspiler);
                foreach (var kv in reps)
                    PatchedEdges[(caller.MethodHandle.Value, kv.Key.MethodHandle.Value)] = 1;
                patchedCount += reps.Count;
            }
            catch (Exception ex)
            {
                Logger.Debug("Skip un-inline for {Type}.{Method}: {Message}", caller.DeclaringType?.FullName ?? "?", caller.Name, ex.InnerException?.Message ?? ex.Message);
            }
        }

        return patchedCount;
    }

    public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase originalMethod)
    {
        var list = instructions.ToList();
        if (!CallerReplacements.TryGetValue(originalMethod, out var reps) || reps.Count == 0)
            return list;

        for (var i = 0; i < list.Count; i++)
        {
            var ci = list[i];
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
            if (ci.operand is not MethodBase callee) continue;
            if (!reps.TryGetValue(callee, out var bridge)) continue;

            var replacement = new CodeInstruction(OpCodes.Call, bridge);
            replacement.labels.AddRange(ci.labels);
            replacement.blocks.AddRange(ci.blocks);
            list[i] = replacement;
        }

        return list;
    }

    private static bool IsTargetGameAssembly(string name) =>
        name.StartsWith("Robust.", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Content.", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("OpenToolkit.", StringComparison.OrdinalIgnoreCase);

    private static bool RequiresCollectibleHost(IEnumerable<Assembly> assemblies) =>
        assemblies.Any(a => AssemblyLoadContext.GetLoadContext(a)?.IsCollectible == true);

    private static DynamicHost GetDynamicHost(IEnumerable<Assembly> targetAssemblies)
    {
        var list = targetAssemblies as Assembly[] ?? targetAssemblies.ToArray();
        var collectible = RequiresCollectibleHost(list);
        var host = collectible
            ? (_collectibleHost ??= new DynamicHost("RobusterUninlineCollectible", AssemblyBuilderAccess.RunAndCollect))
            : (_nonCollectibleHost ??= new DynamicHost("RobusterUninlineDynamic", AssemblyBuilderAccess.Run));

        foreach (var asm in list)
            host.IgnoreAccessChecksTo(asm);

        return host;
    }

    private static MethodInfo? GetOrBuildBridge(MethodInfo target) =>
        BridgeCache.GetOrAdd(target, static m => BuildBridge(m));

    private static MethodInfo? BuildBridge(MethodInfo target)
    {
        try
        {
            if (target.DeclaringType == null) return null;
            if (target.ReturnType.IsByRef || target.ReturnType.IsPointer || target.ReturnType.IsByRefLike) return null;

            var paramTypes = new List<Type>();
            if (!target.IsStatic)
            {
                if (target.DeclaringType.IsValueType) return null;
                paramTypes.Add(target.DeclaringType);
            }

            foreach (var p in target.GetParameters())
            {
                if (p.ParameterType.IsByRef || p.ParameterType.IsPointer || p.ParameterType.IsByRefLike)
                    return null;
                paramTypes.Add(p.ParameterType);
            }

            if (paramTypes.Count > 15) return null;

            var delegateType = System.Linq.Expressions.Expression.GetDelegateType([.. paramTypes, target.ReturnType]);
            var openDelegate = Delegate.CreateDelegate(delegateType, null, target);

            var referencedAssemblies = new List<Assembly>
            {
                target.DeclaringType.Assembly,
                target.ReturnType.Assembly
            };
            referencedAssemblies.AddRange(paramTypes.Select(pt => pt.Assembly));

            var host = GetDynamicHost(referencedAssemblies);
            var seq = Interlocked.Increment(ref _bridgeSeq);
            var tb = host.Module.DefineType($"Bridge_{seq}", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            var delField = tb.DefineField("Target", delegateType, FieldAttributes.Public | FieldAttributes.Static);
            var mb = tb.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, target.ReturnType, [.. paramTypes]);
            mb.SetImplementationFlags(MethodImplAttributes.NoInlining);
            var il = mb.GetILGenerator();
            il.Emit(OpCodes.Ldsfld, delField);
            for (var i = 0; i < paramTypes.Count; i++)
                il.Emit(OpCodes.Ldarg, i);
            il.Emit(OpCodes.Callvirt, delegateType.GetMethod("Invoke")!);
            il.Emit(OpCodes.Ret);

            var built = tb.CreateType()!;
            built.GetField("Target")!.SetValue(null, openDelegate);
            return built.GetMethod("Call");
        }
        catch (Exception ex)
        {
            Logger.Debug("BuildBridge skipped for {Type}.{Method}: {Message}", target.DeclaringType?.FullName ?? "?", target.Name, ex.Message);
            return null;
        }
    }

    private static MethodInfo GetOrBuildTranspilerMethod() =>
        _cachedTranspiler ??= typeof(CallSiteUninliner).GetMethod(nameof(Transpile), BindingFlags.Public | BindingFlags.Static)!;
}

