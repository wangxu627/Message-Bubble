namespace MessageBubble.Models;

public sealed class AppConfig
{
    public double WindowWidth { get; set; } = 360;
    public double WindowHeight { get; set; } = 260;
    public double Opacity { get; set; } = 0.75;
    public double? Left { get; set; }
    public double? Top { get; set; }
    public string? ServerUrl { get; set; }
    public string[] ExcludedTypes { get; set; } = [];
    public int MaxMessages { get; set; } = 10;

    public AppConfig Clone() => new()
    {
        WindowWidth = WindowWidth,
        WindowHeight = WindowHeight,
        Opacity = Opacity,
        Left = Left,
        Top = Top,
        ServerUrl = ServerUrl,
        ExcludedTypes = [.. ExcludedTypes],
        MaxMessages = MaxMessages
    };
}
