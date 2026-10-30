using Robuster.Modding;

namespace Robuster.App.ViewModels;

public sealed record HookDisplayItem(ModHookInfo Hook, bool IsConflicting)
{
    public string HookKind => Hook.HookKind;
    public string TargetType => Hook.TargetType;
    public string TargetMethod => Hook.TargetMethod;
    public string PatchClass => Hook.PatchClass;
}
