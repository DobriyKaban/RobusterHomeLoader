using System.Runtime.CompilerServices;

namespace Robuster.Tests;

internal static class TestDataIsolation
{
    [ModuleInitializer]
    internal static void Init()
    {
        Environment.SetEnvironmentVariable("ROBUSTER_DATA_DIR",
            Path.Combine(Path.GetTempPath(), $"robuster-tests-{Guid.NewGuid():N}"));
    }
}
