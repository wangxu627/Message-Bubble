using System.Windows.Media;
using MessageBubble.Protocol;

namespace MessageBubble.Models;

public sealed class MessageItem(BubbleMessage message)
{
    public DateTime Timestamp => message.Timestamp.LocalDateTime;
    public string Message => message.Text;
    public string Level => message.Level;
    public string SourceIp => message.SourceIp;
    public string TimeText => $"[{Timestamp:HH:mm:ss}]";

    public System.Windows.Media.Brush TextBrush
    {
        get
        {
            var rgb = message.TextRgb;
            return new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }
    }
}
