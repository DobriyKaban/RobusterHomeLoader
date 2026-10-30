namespace Robuster.Modding.Stealth;

/// <summary>
/// Declarative description of what a mod or loader wants hidden from anticheat probes.
/// All entries are strings (not Type references) so registration can occur before
/// target types are loaded into memory.
/// </summary>
public sealed class HideManifest
{
    /// <summary>EntitySystem FullNames to filter out from EntitySystemManager.GetEntitySystemTypes.</summary>
    public List<string> Systems { get; init; } = [];

    /// <summary>Component FullNames to filter out from ComponentFactory.AllRegisteredTypes.</summary>
    public List<string> Comps { get; init; } = [];

    /// <summary>IoC service/implementation FullNames to filter out from DependencyCollection.GetRegisteredTypes.</summary>
    public List<string> Ioc { get; init; } = [];

    /// <summary>CVar names to filter out from IConfigurationManager.GetRegisteredCVars.</summary>
    public List<string> Cvars { get; init; } = [];

    /// <summary>Command names to remove from IConsoleHost.AvailableCommands.</summary>
    public List<string> Commands { get; init; } = [];

    /// <summary>Substring keywords to scrub from Environment.StackTrace and Exception.StackTrace.</summary>
    public List<string> StackNames { get; init; } = [];
}
