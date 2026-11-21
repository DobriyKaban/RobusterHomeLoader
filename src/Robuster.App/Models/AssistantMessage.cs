using Avalonia.Layout;

namespace Robuster.App.Models;

public sealed class AssistantMessage
{
    private string[]? _lines;

    public required string Text { get; init; }
    public bool IsUser { get; init; }
    public string Time { get; init; } = DateTime.Now.ToString("HH:mm");
    public HorizontalAlignment Alignment => IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    /// <summary>
    /// Hard newlines rendered as separate TextBlocks: a single TextBlock mixing '\n'
    /// and TextWrapping mis-measures its height in Avalonia 11.2, overlapping and clipping lines.
    /// </summary>
    public IReadOnlyList<string> Lines => _lines ??= Text.Split('\n');
}