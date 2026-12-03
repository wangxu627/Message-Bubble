using System.Windows.Media;

namespace MessageBubble.Models;

public sealed class MessageItem
{
    public required string Id { get; init; }
    public required DateTime Timestamp { get; init; }
    public required string Message { get; init; }
    public required string Level { get; init; }
    public required string SourceIp { get; init; }

    public string TimeText => $"[{Timestamp:HH:mm:ss}]";

    public System.Windows.Media.Brush LevelBrush => Level.ToLowerInvariant() switch
    {
        "warn" or "warning" => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFB, 0xBF, 0x24)),
        "error" or "err" or "danger" => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF8, 0x71, 0x71)),
        "success" or "ok" => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0xDE, 0x80)),
        _ => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF3, 0xF4, 0xF6)),
    };
}
