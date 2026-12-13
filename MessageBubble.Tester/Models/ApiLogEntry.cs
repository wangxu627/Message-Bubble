using System.Windows.Media;

namespace MessageBubble.Tester.Models;

public sealed class ApiLogEntry
{
    private static readonly Brush OkBrush = CreateFrozen(0x16, 0xA3, 0x4A);
    private static readonly Brush ErrBrush = CreateFrozen(0xDC, 0x26, 0x26);

    public required DateTime Timestamp { get; init; }
    public required string Method { get; init; }
    public required string Path { get; init; }
    public required string FullUrl { get; init; }
    public required int StatusCode { get; init; }
    public required long ElapsedMs { get; init; }
    public required bool Success { get; init; }
    public required string RequestHeadersPreview { get; init; }
    public required string RequestBody { get; init; }
    public required string ResponseBody { get; init; }

    public string Summary =>
        $"[{Timestamp:HH:mm:ss}] {Method,-6} {Path} -> {(StatusCode > 0 ? StatusCode.ToString() : "ERR")} ({ElapsedMs}ms)";

    public Brush StatusBrush => Success ? OkBrush : ErrBrush;

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
