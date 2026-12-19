using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Robuster.App.Services;

public sealed class SingleInstanceBridge : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Action<string?>? _onActivate;
    private bool _hasLock;

    public bool IsPrimary { get; }
    public static string? PendingStartupUri { get; set; }
    public static SingleInstanceBridge? Active { get; private set; }

    private SingleInstanceBridge(Mutex mutex, string pipeName, bool isPrimary)
    {
        _mutex = mutex;
        _pipeName = pipeName;
        IsPrimary = isPrimary;
        _hasLock = isPrimary;
    }

    public static SingleInstanceBridge AcquireOrForward(string[] args)
    {
        var pipeName = BuildUserPipeName();
        var mutexName = OperatingSystem.IsWindows()
            ? @"Local\" + pipeName
            : pipeName;

        var mutex = new Mutex(false, mutexName);
        var acquired = false;
        try
        {
            acquired = mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        var bridge = new SingleInstanceBridge(mutex, pipeName, acquired);
        var startupUri = ExtractServerUri(args);

        if (acquired)
        {
            PendingStartupUri = startupUri;
            Active = bridge;
            bridge.StartListener();
            return bridge;
        }

        TryForwardToPrimary(pipeName, startupUri);
        mutex.Dispose();
        return bridge;
    }

    public static string? ExtractServerUri(IEnumerable<string> args)
    {
        foreach (var raw in args)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var candidate = raw.Trim().Trim('"');
            if (candidate.StartsWith("ss14://", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith("ss14s://", StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }
        return null;
    }

    public void BindActivationHandler(Action<string?> onActivate)
    {
        _onActivate = onActivate;
    }

    private void StartListener()
    {
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(_cts.Token);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var payload = await reader.ReadToEndAsync(_cts.Token);
                    HandleIncomingPayload(payload);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(150);
                }
            }
        });
    }

    private void HandleIncomingPayload(string? payload)
    {
        var handler = _onActivate;
        if (handler == null) return;

        var trimmed = payload?.Trim() ?? "";
        string? uri = null;
        if (trimmed.StartsWith("OPEN:", StringComparison.Ordinal))
        {
            var candidate = trimmed["OPEN:".Length..].Trim();
            if (!string.IsNullOrWhiteSpace(candidate))
                uri = candidate;
        }

        handler(uri);
    }

    private static void TryForwardToPrimary(string pipeName, string? startupUri)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            client.Connect(1500);
            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            var message = string.IsNullOrWhiteSpace(startupUri) ? "ACTIVATE" : $"OPEN:{startupUri}";
            writer.Write(message);
            writer.Flush();
        }
        catch
        {
        }
    }

    private static string BuildUserPipeName()
    {
        var scope = $"{Environment.UserDomainName}\\{Environment.UserName}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)))[..12];
        return $"RobusterHomeLoader_IPC_{hash}";
    }

    public void Dispose()
    {
        if (Active == this) Active = null;
        try { _cts.Cancel(); } catch { }
        try { _cts.Dispose(); } catch { }
        if (_hasLock)
        {
            _hasLock = false;
            try { _mutex.ReleaseMutex(); } catch { }
        }
        try { _mutex.Dispose(); } catch { }
    }
}

