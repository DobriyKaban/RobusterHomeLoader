using System.Collections.Concurrent;

namespace Robuster.Modding.Stealth;

public static class EnvironmentScrubber
{
    private static readonly string[] BuiltInProtectedPrefixes =
    [
        "ROBUSTER_",
        "MARSEY_"
    ];

    private static readonly ConcurrentDictionary<string, byte> ExtraProtectedVars = new(StringComparer.OrdinalIgnoreCase);
    [ThreadStatic] private static bool _inConsume;

    internal static bool IsConsuming => _inConsume;

    public static string? Consume(string variableName)
    {
        if (string.IsNullOrWhiteSpace(variableName)) return null;
        string? value;
        _inConsume = true;
        try
        {
            value = Environment.GetEnvironmentVariable(variableName);
        }
        finally
        {
            _inConsume = false;
        }
        Environment.SetEnvironmentVariable(variableName, null);
        ExtraProtectedVars.TryAdd(variableName, 0);
        return value;
    }

    public static void ConsumeMany(params string[] variableNames)
    {
        foreach (var name in variableNames)
            Consume(name);
    }

    public static void RegisterProtected(IEnumerable<string> variableNames)
    {
        foreach (var name in variableNames)
        {
            if (!string.IsNullOrWhiteSpace(name))
                ExtraProtectedVars.TryAdd(name.Trim(), 0);
        }
    }

    public static bool IsProtectedVariable(string? variableName)
    {
        if (string.IsNullOrWhiteSpace(variableName)) return false;

        foreach (var prefix in BuiltInProtectedPrefixes)
        {
            if (variableName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return ExtraProtectedVars.ContainsKey(variableName.Trim());
    }
}

