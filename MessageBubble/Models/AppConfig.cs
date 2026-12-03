namespace MessageBubble.Models;

public sealed class AppConfig
{
    public double WindowWidth { get; set; } = 360;
    public double WindowHeight { get; set; } = 260;
    public double Opacity { get; set; } = 0.75;
    public double? Left { get; set; }
    public double? Top { get; set; }
    public string BindHost { get; set; } = "127.0.0.1";
    public int ApiPort { get; set; } = 18520;
    public int MaxMessages { get; set; } = 10;

    public AppConfig Clone() => new()
    {
        WindowWidth = WindowWidth,
        WindowHeight = WindowHeight,
        Opacity = Opacity,
        Left = Left,
        Top = Top,
        BindHost = BindHost,
        ApiPort = ApiPort,
        MaxMessages = MaxMessages
    };
}
