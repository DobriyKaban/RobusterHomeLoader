using Robuster.Modding;

namespace Robuster.UiTests;

public sealed class RefreshableTestMod : IRobusterMod
{
    public string Id => "refreshable-test-mod";
    public string Name => "Refreshable Test Mod";
    public string Version => "1.0";
    public string Description => "Test module for launcher UI state.";
    public bool IsEnabled { get; set; } = true;
    public void OnPreload(IModContext context) { }
    public void OnEngineLoaded(IModContext context) { }
}
