using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpZstd.Interop;

namespace Robuster.Loader.FileApi;

public static class ZStd
{
    private static readonly object ResolverLock = new();
    private static bool _resolverSet;

    [ModuleInitializer]
    public static void InitZStd()
    {
        lock (ResolverLock)
        {
            if (_resolverSet) return;

            try
            {
                NativeLibrary.SetDllImportResolver(typeof(Zstd).Assembly, ResolveZstd);
                _resolverSet = true;
            }
            catch (InvalidOperationException)
            {
                _resolverSet = true;
            }
        }
    }

    private static IntPtr ResolveZstd(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name == "zstd")
        {
            if (OperatingSystem.IsLinux())
            {
                if (NativeLibrary.TryLoad("zstd.so", assembly, path, out var handle))
                    return handle;
                if (NativeLibrary.TryLoad("libzstd.so.1", assembly, path, out handle))
                    return handle;
                if (NativeLibrary.TryLoad("libzstd.so", assembly, path, out handle))
                    return handle;
            }
            else if (OperatingSystem.IsWindows())
            {
                if (NativeLibrary.TryLoad("libzstd.dll", assembly, path, out var handle))
                    return handle;
                if (NativeLibrary.TryLoad("zstd.dll", assembly, path, out handle))
                    return handle;
            }
        }

        return IntPtr.Zero;
    }
}
