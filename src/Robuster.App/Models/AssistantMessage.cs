using Avalonia.Layout;

namespace Robuster.App.Models;

public sealed class AssistantMessage
{
    public required string Text { get; init; }
    public bool IsUser { get; init; }
    public string Time { get; init; } = DateTime.Now.ToString("HH:mm");
    public HorizontalAlignment Alignment => IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;
}