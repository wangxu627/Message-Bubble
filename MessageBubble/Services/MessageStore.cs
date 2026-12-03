using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using MessageBubble.Models;

namespace MessageBubble.Services;

public sealed partial class MessageStore
{
    private readonly Dispatcher _dispatcher;
    private readonly LogService _logService;
    private readonly ConfigService _configService;
    private long _counter;

    public ObservableCollection<MessageItem> Messages { get; } = [];

    public MessageStore(Dispatcher dispatcher, LogService logService, ConfigService configService)
    {
        _dispatcher = dispatcher;
        _logService = logService;
        _configService = configService;
    }

    [GeneratedRegex(@"[\r\n\t]+")]
    private static partial Regex MultiLineWhitespaceRegex();

    public MessageItem Enqueue(string rawMessage, string? level = null, string? sourceIp = null)
    {
        var normalized = MultiLineWhitespaceRegex().Replace(rawMessage ?? string.Empty, " ").Trim();
        var now = DateTime.Now;
        var seq = Interlocked.Increment(ref _counter);
        var item = new MessageItem
        {
            Id = $"{now:yyyyMMddHHmmss}-{seq:D3}",
            Timestamp = now,
            Message = normalized,
            Level = string.IsNullOrWhiteSpace(level) ? "info" : level.Trim().ToLowerInvariant(),
            SourceIp = string.IsNullOrWhiteSpace(sourceIp) ? "127.0.0.1" : sourceIp
        };

        // Always persist every received message to log file first
        _logService.WriteMessage(item);

        // Update UI collection on WPF dispatcher thread, keeping newest at the bottom and capping at MaxMessages (10)
        void ApplyToCollection()
        {
            var max = Math.Max(1, _configService.Current.MaxMessages);
            Messages.Add(item);
            while (Messages.Count > max)
            {
                Messages.RemoveAt(0);
            }
        }

        if (_dispatcher.CheckAccess())
        {
            ApplyToCollection();
        }
        else
        {
            _dispatcher.Invoke(ApplyToCollection);
        }

        return item;
    }

    public void ClearDisplay()
    {
        if (_dispatcher.CheckAccess())
        {
            Messages.Clear();
        }
        else
        {
            _dispatcher.Invoke(() => Messages.Clear());
        }
    }

    public int Count => _dispatcher.CheckAccess()
        ? Messages.Count
        : _dispatcher.Invoke(() => Messages.Count);
}
