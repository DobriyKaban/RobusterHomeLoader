using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;

namespace Robuster.Modding.Stealth;

public static class AssemblyLoadSilencer
{
    private static readonly ConcurrentDictionary<MethodInfo, Harmony> PatchedCallbacks = new();
    private static readonly MethodInfo PrefixGateMethod =
        typeof(AssemblyLoadSilencer).GetMethod(nameof(GateAssemblyLoadCallback), BindingFlags.Static | BindingFlags.NonPublic)!;

    [ThreadStatic]
    private static int _threadSuppressionDepth;
    private static int _globalSuppressionDepth;

    public static bool IsSuppressed => _threadSuppressionDepth > 0 || Volatile.Read(ref _globalSuppressionDepth) > 0;

    public static IDisposable Suppress(bool global = false)
    {
        if (global)
            Interlocked.Increment(ref _globalSuppressionDepth);
        else
            _threadSuppressionDepth++;

        return new SuppressionScope(global);
    }

    public static int SilenceExistingWatchers(Harmony harmony)
    {
        ArgumentNullException.ThrowIfNull(harmony);
        var hooked = 0;

        foreach (var target in EnumerateEventSubscribers())
        {
            var method = target.Method;
            var declaringAsm = method.DeclaringType?.Assembly;
            if (declaringAsm != null && StealthManager.IsHiddenAsm(declaringAsm))
                continue;

            if (!PatchedCallbacks.TryAdd(method, harmony))
                continue;

            try
            {
                harmony.Patch(method, prefix: new HarmonyMethod(PrefixGateMethod));
                hooked++;
            }
            catch
            {
                PatchedCallbacks.TryRemove(method, out _);
            }
        }

        return hooked;
    }

    public static void RestoreAllWatchers(Harmony? harmony = null)
    {
        foreach (var (method, patcher) in PatchedCallbacks.ToArray())
        {
            var activeHarmony = harmony ?? patcher;
            try
            {
                activeHarmony.Unpatch(method, HarmonyPatchType.Prefix, activeHarmony.Id);
            }
            catch
            {
            }
            PatchedCallbacks.TryRemove(method, out _);
        }
    }

    private static IEnumerable<Delegate> EnumerateEventSubscribers()
    {
        foreach (var del in ExtractSubscribers(typeof(AssemblyLoadContext), null, "AssemblyLoad"))
            yield return del;

        foreach (var del in ExtractSubscribers(typeof(AppDomain), AppDomain.CurrentDomain, "AssemblyLoad"))
            yield return del;
    }

    private static IEnumerable<Delegate> ExtractSubscribers(Type hostType, object? instance, string fieldName)
    {
        MulticastDelegate? multicast = null;
        try
        {
            var field = hostType.GetField(fieldName, BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic);
            multicast = field?.GetValue(instance) as MulticastDelegate;
        }
        catch
        {
        }

        if (multicast == null) yield break;

        foreach (var subscriber in multicast.GetInvocationList())
            yield return subscriber;
    }

    private static bool GateAssemblyLoadCallback(object[]? __args)
    {
        if (IsSuppressed) return false;
        if (__args == null) return true;

        foreach (var arg in __args)
        {
            if (arg is AssemblyLoadEventArgs loadArgs && StealthManager.IsHiddenAsm(loadArgs.LoadedAssembly))
                return false;
            if (arg is Assembly asm && StealthManager.IsHiddenAsm(asm))
                return false;
        }

        return true;
    }

    private sealed class SuppressionScope(bool global) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            if (global)
                Interlocked.Decrement(ref _globalSuppressionDepth);
            else if (_threadSuppressionDepth > 0)
                _threadSuppressionDepth--;
        }
    }
}

