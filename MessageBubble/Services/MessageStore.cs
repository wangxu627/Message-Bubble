using System.Collections.ObjectModel;
using MessageBubble.Models;
using MessageBubble.Protocol;

namespace MessageBubble.Services;

// 调用方在 WPF 调度线程上交付事件，保持显示和清屏顺序一致。
public sealed class MessageStore(LogService logService, ConfigService configService)
{
    public ObservableCollection<MessageItem> Messages { get; } = [];

    public void Receive(MessageEvent messageEvent)
    {
        if (messageEvent.Action == MessageEvent.Clear)
        {
            ClearDisplay();
        }
        else if (messageEvent is { Action: MessageEvent.Show, Message: { } message }
            && !string.IsNullOrWhiteSpace(message.Text) && !string.IsNullOrWhiteSpace(message.Level))
        {
            var item = new MessageItem(message);
            logService.WriteMessage(item);
            if (message.IsExcluded(configService.Current.ExcludedTypes))
            {
                return;
            }

            Messages.Add(item);
            while (Messages.Count > Math.Max(1, configService.Current.MaxMessages))
            {
                Messages.RemoveAt(0);
            }
        }
    }

    public void ClearDisplay() => Messages.Clear();
}
