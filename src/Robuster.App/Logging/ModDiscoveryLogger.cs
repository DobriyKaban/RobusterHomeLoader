using Robuster.Modding;
using Serilog;

namespace Robuster.App.Logging;

public sealed class ModDiscoveryLogger : IRobusterLogger
{
    private readonly ILogger _logger = Log.ForContext<ModManager>();
    public void Debug(string message, params object?[] args) => _logger.Debug(message, args);
    public void Information(string message, params object?[] args) => _logger.Information(message, args);
    public void Warning(string message, params object?[] args) => _logger.Warning(message, args);
    public void Warning(Exception ex, string message, params object?[] args) => _logger.Warning(ex, message, args);
    public void Error(string message, params object?[] args) => _logger.Error(message, args);
    public void Error(Exception ex, string message, params object?[] args) => _logger.Error(ex, message, args);
}
