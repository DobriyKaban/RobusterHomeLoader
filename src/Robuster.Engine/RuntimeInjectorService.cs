using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Serilog;

namespace Robuster.Engine;

public sealed record InjectableProcessInfo(int Pid, string ProcessName, string Title)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Title)
        ? $"{ProcessName} (PID {Pid})"
        : $"{Title} — {ProcessName} (PID {Pid})";
}

public sealed record InjectionResult(bool Success, uint ExitCode, string Message, bool SuggestPreloadFallback = false);

public sealed record RuntimeInjectorDiagnostics(
    bool IsPlatformSupported,
    bool HasBootstrapDll,
    bool HasPayloadHelperDll,
    string? BootstrapDirectory,
    bool IsElevated);

public sealed class RuntimeInjectorService
{
    private const int ScratchSize = 0x2000;
    private const int DataOffset = 0x1000;

    private const uint ProcessCreateThread = 0x0002;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessVmOperation = 0x0008;
    private const uint ProcessVmWrite = 0x0020;
    private const uint ProcessVmRead = 0x0010;
    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;
    private const uint PageExecuteRead = 0x20;
    private const uint WaitObject0 = 0x00000000;
    private const uint WaitTimeout = 0x00000102;

    private const uint TokenQuery = 0x0008;
    private const int TokenElevationClass = 20;

    private static readonly string[] KnownGameExecutablePrefixes =
    [
        "Robuster.Loader",
        "SS14.Loader",
        "Robust.Client",
        "Space Station 14"
    ];

    private readonly ILogger _logger = Log.ForContext<RuntimeInjectorService>();
    private readonly HashSet<int> _trackedPids = [];
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _pidGates = new();
    private readonly object _pidSync = new();

    public void TrackGameProcess(Process process)
    {
        lock (_pidSync)
            _trackedPids.Add(process.Id);
    }

    public void UntrackGameProcess(int pid)
    {
        lock (_pidSync)
            _trackedPids.Remove(pid);
        _pidGates.TryRemove(pid, out _);
    }

    public bool IsInjectorAvailable => ResolveBootstrapDirectory() != null;

    public RuntimeInjectorDiagnostics GetDiagnostics()
    {
        var supported = OperatingSystem.IsWindows() && Environment.Is64BitProcess;
        var resolved = ResolveBootstrapDirectory();
        if (resolved != null)
            return new RuntimeInjectorDiagnostics(supported, true, true, resolved, IsCurrentProcessElevated());

        var hasBootstrap = false;
        var hasHelper = false;
        string? partialDir = null;

        foreach (var dir in EnumerateCandidateDirectories())
        {
            if (!Directory.Exists(dir)) continue;
            var boot = File.Exists(Path.Combine(dir, "bootstrap.dll"));
            var help = File.Exists(Path.Combine(dir, "Payload.HotReload.dll"));
            if (!boot && !help) continue;
            hasBootstrap = boot;
            hasHelper = help;
            partialDir = Path.GetFullPath(dir);
            break;
        }

        return new RuntimeInjectorDiagnostics(supported, hasBootstrap, hasHelper, partialDir, IsCurrentProcessElevated());
    }

    public string? ResolveBootstrapDirectory()
    {
        foreach (var dir in EnumerateCandidateDirectories())
        {
            var bootstrap = Path.Combine(dir, "bootstrap.dll");
            var helper = Path.Combine(dir, "Payload.HotReload.dll");
            if (File.Exists(bootstrap) && File.Exists(helper))
                return Path.GetFullPath(dir);
        }

        return null;
    }

    private static IEnumerable<string> EnumerateCandidateDirectories()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "injector"),
            Path.Combine(AppContext.BaseDirectory, "bin", "injector"),
            Path.Combine(AppContext.BaseDirectory, "..", "bin", "injector"),
            AppContext.BaseDirectory,
            Path.Combine(Directory.GetCurrentDirectory(), "injector"),
            Path.Combine(Directory.GetCurrentDirectory(), "bin", "injector")
        };

        var cursor = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && cursor != null; i++, cursor = cursor.Parent)
            candidates.Add(Path.Combine(cursor.FullName, "injector", "target", "release"));

        foreach (var dir in candidates)
        {
            if (!string.IsNullOrWhiteSpace(dir))
                yield return dir;
        }
    }

    public static bool IsCurrentProcessElevated()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var hToken = IntPtr.Zero;
        try
        {
            using var proc = Process.GetCurrentProcess();
            if (!OpenProcessToken(proc.Handle, TokenQuery, out hToken))
                return false;

            var size = sizeof(uint);
            var ptr = Marshal.AllocHGlobal(size);
            try
            {
                if (GetTokenInformation(hToken, TokenElevationClass, ptr, (uint)size, out _))
                    return Marshal.ReadInt32(ptr) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch
        {
        }
        finally
        {
            if (hToken != IntPtr.Zero) CloseHandle(hToken);
        }

        return false;
    }

    public IReadOnlyList<InjectableProcessInfo> FindRunningTargets()
    {
        if (!OperatingSystem.IsWindows())
            return [];

        var results = new List<InjectableProcessInfo>();
        int[] trackedSnapshot;
        lock (_pidSync)
            trackedSnapshot = [.. _trackedPids];

        var selfPid = Environment.ProcessId;
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == selfPid || proc.HasExited)
                    continue;

                var isTracked = Array.IndexOf(trackedSnapshot, proc.Id) >= 0;
                var isGameName = KnownGameExecutablePrefixes.Any(prefix =>
                    proc.ProcessName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

                if (!isTracked && !isGameName)
                    continue;

                if (!HasDotNetRuntimeLoaded(proc))
                    continue;

                results.Add(new InjectableProcessInfo(proc.Id, proc.ProcessName, proc.MainWindowTitle));
            }
            catch
            {
            }
            finally
            {
                proc.Dispose();
            }
        }

        return results
            .OrderByDescending(p => Array.IndexOf(trackedSnapshot, p.Pid) >= 0)
            .ThenBy(p => p.Pid)
            .ToList();
    }

    public async Task<InjectionResult> InjectAsync(int pid, string payloadDllPath, string? typeName = null, string? methodName = null)
    {
        var gate = _pidGates.GetOrAdd(pid, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => InjectCore(pid, payloadDllPath, typeName, methodName)).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private InjectionResult InjectCore(int pid, string payloadDllPath, string? typeName, string? methodName)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            return new InjectionResult(false, 1, "Runtime-инжект поддерживается только на Windows x64.");

        if (string.IsNullOrWhiteSpace(payloadDllPath) || !File.Exists(payloadDllPath))
            return new InjectionResult(false, 0x80070002, "Файл DLL патча не найден на диске.");

        var bootstrapDir = ResolveBootstrapDirectory();
        if (bootstrapDir == null)
        {
            var diag = GetDiagnostics();
            var missing = (!diag.HasBootstrapDll, !diag.HasPayloadHelperDll) switch
            {
                (true, true) => "bootstrap.dll и Payload.HotReload.dll",
                (true, false) => "bootstrap.dll",
                (false, true) => "Payload.HotReload.dll",
                _ => "компоненты инжектора"
            };
            return new InjectionResult(
                false,
                0x80070002,
                $"Не найдены {missing}. Проверьте карантин антивируса (Windows Defender), выполните build.bat --publish или переключитесь на режим «При запуске».",
                SuggestPreloadFallback: true);
        }

        var bootstrapPath = Path.Combine(bootstrapDir, "bootstrap.dll");
        var fullPayloadPath = Path.GetFullPath(payloadDllPath);

        try
        {
            using var proc = Process.GetProcessById(pid);
            if (proc.HasExited)
                return new InjectionResult(false, 1, $"Процесс PID {pid} уже завершён.");
            if (!HasDotNetRuntimeLoaded(proc))
                return new InjectionResult(false, 0x80008082, $"В процессе PID {pid} ещё не загружен .NET (hostfxr/coreclr). Подождите 1–2 секунды после запуска игры.");
        }
        catch (Exception ex)
        {
            return new InjectionResult(false, 1, $"Не удалось найти процесс PID {pid}: {ex.Message}");
        }

        var hProc = OpenProcess(ProcessCreateThread | ProcessVmOperation | ProcessVmWrite | ProcessQueryInformation | ProcessVmRead, false, (uint)pid);
        if (hProc == IntPtr.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            return new InjectionResult(false, (uint)err, BuildWin32FailureMessage("OpenProcess", err), SuggestPreloadFallback: true);
        }

        try
        {
            if (IsWow64Process(hProc, out var isWow64) && isWow64)
                return new InjectionResult(false, 1, "Целевой процесс 32-битный, требуется x64 процесс игры.");

            var k32 = GetModuleHandleW("kernel32.dll");
            var loadLibrary = GetProcAddress(k32, "LoadLibraryW");
            var getProc = GetProcAddress(k32, "GetProcAddress");
            var exitThread = GetProcAddress(k32, "ExitThread");
            if (loadLibrary == IntPtr.Zero || getProc == IntPtr.Zero || exitThread == IntPtr.Zero)
                return new InjectionResult(false, 1, "Не удалось получить адреса LoadLibraryW/GetProcAddress/ExitThread.");

            var remoteMem = VirtualAllocEx(hProc, IntPtr.Zero, (nuint)ScratchSize, MemCommit | MemReserve, PageReadWrite);
            if (remoteMem == IntPtr.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                return new InjectionResult(false, (uint)err, BuildWin32FailureMessage("VirtualAllocEx", err), SuggestPreloadFallback: true);
            }

            try
            {
                var page = BuildScratchPage(
                    bootstrapPath,
                    fullPayloadPath,
                    typeName ?? string.Empty,
                    string.IsNullOrWhiteSpace(methodName) ? "Initialize" : methodName,
                    (ulong)remoteMem,
                    (ulong)loadLibrary,
                    (ulong)getProc,
                    (ulong)exitThread);

                if (!WriteProcessMemory(hProc, remoteMem, page, (nuint)page.Length, out _))
                {
                    var err = Marshal.GetLastWin32Error();
                    return new InjectionResult(false, (uint)err, BuildWin32FailureMessage("WriteProcessMemory", err), SuggestPreloadFallback: true);
                }

                VirtualProtectEx(hProc, remoteMem, DataOffset, PageExecuteRead, out _);

                var hThread = CreateRemoteThread(hProc, IntPtr.Zero, 0, remoteMem, IntPtr.Zero, 0, out _);
                if (hThread == IntPtr.Zero)
                {
                    var err = Marshal.GetLastWin32Error();
                    return new InjectionResult(false, (uint)err, BuildWin32FailureMessage("CreateRemoteThread", err), SuggestPreloadFallback: true);
                }

                try
                {
                    var wait = WaitForSingleObject(hThread, 15_000);
                    if (wait == WaitTimeout)
                        return new InjectionResult(false, 1, "Таймаут ожидания ответа от процесса игры (15 с).");
                    if (wait != WaitObject0)
                        return new InjectionResult(false, 1, $"Ошибка ожидания потока инжекта ({wait}).");

                    if (!GetExitCodeThread(hThread, out var exitCode))
                        return new InjectionResult(false, 1, "Не удалось получить код возврата потока инжекта.");

                    if (exitCode == 0)
                    {
                        _logger.Information("Injected {Payload} into PID {Pid}", Path.GetFileName(fullPayloadPath), pid);
                        return new InjectionResult(true, 0, $"Патч «{Path.GetFileName(fullPayloadPath)}» успешно внедрён (PID {pid}).");
                    }

                    var desc = DecodeHResult(exitCode);
                    _logger.Warning("Injection returned 0x{Code:X8} ({Desc}) for {Payload}", exitCode, desc, fullPayloadPath);
                    if (exitCode == 1)
                    {
                        return new InjectionResult(
                            false,
                            exitCode,
                            "bootstrap.dll не загрузился в процесс игры (код 1). Возможно, антивирус заблокировал DLL или её заблокировала политика доступа — добавьте папку лаунчера в исключения или используйте режим «При запуске».",
                            SuggestPreloadFallback: true);
                    }

                    var suggestFallback = exitCode is 0x80070005 or 0x80070002;
                    return new InjectionResult(false, exitCode, $"Ошибка инжекта 0x{exitCode:X8}: {desc}", suggestFallback);
                }
                finally
                {
                    CloseHandle(hThread);
                }
            }
            finally
            {
                VirtualFreeEx(hProc, remoteMem, 0, MemRelease);
            }
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    public static byte[] BuildScratchPage(
        string bootstrapPath,
        string payloadPath,
        string typeName,
        string methodName,
        ulong remoteBase,
        ulong loadLibraryW,
        ulong getProcAddress,
        ulong exitThread)
    {
        var page = new byte[ScratchSize];

        var pathBytes = Encoding.Unicode.GetBytes(bootstrapPath + "\0");
        var tripleBytes = Encoding.Unicode.GetBytes($"{payloadPath}\0{typeName}\0{methodName}\0");
        var symBytes = Encoding.ASCII.GetBytes("payload_loader_start\0");

        if (DataOffset + pathBytes.Length + tripleBytes.Length + symBytes.Length > ScratchSize)
            throw new InvalidOperationException("Путь к DLL слишком длинный для страницы памяти инжектора.");

        var pathOff = DataOffset;
        var tripleOff = pathOff + pathBytes.Length;
        var symOff = tripleOff + tripleBytes.Length;

        Buffer.BlockCopy(pathBytes, 0, page, pathOff, pathBytes.Length);
        Buffer.BlockCopy(tripleBytes, 0, page, tripleOff, tripleBytes.Length);
        Buffer.BlockCopy(symBytes, 0, page, symOff, symBytes.Length);

        EmitShellcode(
            page,
            remoteBase + (ulong)pathOff,
            remoteBase + (ulong)symOff,
            remoteBase + (ulong)tripleOff,
            loadLibraryW,
            getProcAddress,
            exitThread);

        return page;
    }

    private static void EmitShellcode(
        byte[] buf,
        ulong pathAddr,
        ulong symAddr,
        ulong tripleAddr,
        ulong loadLibrary,
        ulong getProc,
        ulong exitThread)
    {
        var offset = 0;
        void U8(byte b) => buf[offset++] = b;
        void U64(ulong v)
        {
            BitConverter.TryWriteBytes(buf.AsSpan(offset, 8), v);
            offset += 8;
        }

        U8(0x48); U8(0x83); U8(0xEC); U8(0x28);
        U8(0x48); U8(0xB9); U64(pathAddr);
        U8(0x48); U8(0xB8); U64(loadLibrary);
        U8(0xFF); U8(0xD0);
        U8(0x48); U8(0x85); U8(0xC0);
        U8(0x74); U8(0x2E);
        U8(0x48); U8(0x89); U8(0xC1);
        U8(0x48); U8(0xBA); U64(symAddr);
        U8(0x48); U8(0xB8); U64(getProc);
        U8(0xFF); U8(0xD0);
        U8(0x48); U8(0x85); U8(0xC0);
        U8(0x74); U8(0x10);
        U8(0x48); U8(0xB9); U64(tripleAddr);
        U8(0xFF); U8(0xD0);
        U8(0x89); U8(0xC1);
        U8(0xEB); U8(0x05);
        U8(0xB9); U8(0x01); U8(0x00); U8(0x00); U8(0x00);
        U8(0x48); U8(0xB8); U64(exitThread);
        U8(0xFF); U8(0xD0);
    }

    public static string DecodeHResult(uint code) => code switch
    {
        0 => "Успешно",
        1 => "Ошибка bootstrap-стаба (LoadLibrary/GetProcAddress)",
        0x80070002 => "Файл сборки payload не найден",
        0x80070005 => "Отказано в доступе (проверьте права и антивирус)",
        0x80131522 => "Целевой тип не найден в сборке",
        0x80131513 => "Не найден метод Initialize()/Entry() и классы [HarmonyPatch]",
        0x80008081 => "Hostfxr: InvalidArgFailure",
        0x80008082 => "Hostfxr: не загружен в целевой процесс",
        0x80008085 => "Hostfxr: несовместимый runtimeconfig",
        _ => "Исключение CLR или ошибка инициализации мода"
    };

    private static string BuildWin32FailureMessage(string step, int win32Error)
    {
        if (win32Error == 5)
        {
            var elevationTip = IsCurrentProcessElevated()
                ? "Возможна блокировка антивирусом/защитником (Windows Defender) — добавьте папку лаунчера в исключения или используйте режим «При запуске»."
                : "Запустите лаунчер от имени администратора (или добавьте папку лаунчера в исключения антивируса) либо переключитесь на режим «При запуске».";
            return $"{step}: отказано в доступе (Win32 5). {elevationTip}";
        }

        if (win32Error == 87)
            return $"{step}: процесс уже недоступен или завершён (Win32 87). Обновите список процессов.";

        return $"{step}: ошибка Win32 ({win32Error}). Возможна блокировка антивирусом — при повторении используйте режим «При запуске».";
    }

    private static bool HasDotNetRuntimeLoaded(Process proc)
    {
        try
        {
            foreach (ProcessModule module in proc.Modules)
            {
                var name = module.ModuleName;
                if (name.Equals("hostfxr.dll", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
        }
        return false;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string moduleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, nuint size, uint allocationType, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, nuint size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtectEx(IntPtr process, IntPtr address, nuint size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr process, IntPtr baseAddress, byte[] buffer, nuint size, out nuint bytesWritten);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr threadAttributes, nuint stackSize, IntPtr startAddress, IntPtr parameter, uint creationFlags, out uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeThread(IntPtr thread, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsWow64Process(IntPtr process, out bool wow64Process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation, uint tokenInformationLength, out uint returnLength);
}

