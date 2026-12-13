using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using MessageBubble.Models;

namespace MessageBubble.Services;

public sealed partial class MessageStore
{
    public const int MaxMessageLength = 4000;
    public const int MaxTtlSeconds = 86400;

    private readonly Dispatcher _dispatcher;
    private readonly LogService _logService;
    private readonly ConfigService _configService;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _ttlTokens = new();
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
        return Enqueue(new MessageInput
        {
            Message = rawMessage,
            Level = level
        }, sourceIp).Item;
    }

    public EnqueueResult Enqueue(MessageInput input, string? sourceIp = null)
    {
        var normalized = NormalizeText(input.Message, MaxMessageLength);
        var now = DateTime.Now;
        var seq = Interlocked.Increment(ref _counter);

        var tags = (input.Tags ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => NormalizeText(t, 24))
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToArray();

        int? ttl = input.TtlSeconds is > 0
            ? Math.Clamp(input.TtlSeconds.Value, 1, MaxTtlSeconds)
            : null;

        var item = new MessageItem
        {
            Id = $"{now:yyyyMMddHHmmss}-{seq:D3}",
            Timestamp = now,
            Message = normalized,
            Level = MessageItem.NormalizeLevel(input.Level),
            SourceIp = string.IsNullOrWhiteSpace(sourceIp) ? "127.0.0.1" : sourceIp,
            Title = NormalizeOptionalText(input.Title, 120),
            Category = NormalizeOptionalText(input.Category, 32),
            Source = NormalizeOptionalText(input.Source, 48),
            Tags = tags,
            TtlSeconds = ttl,
            DedupeKey = NormalizeOptionalText(input.DedupeKey, 64)
        };

        // Always persist every received message to log file first
        _logService.WriteMessage(item);

        var updated = false;
        void ApplyToCollection()
        {
            var max = Math.Max(1, _configService.Current.MaxMessages);

            if (!string.IsNullOrEmpty(item.DedupeKey))
            {
                for (var i = 0; i < Messages.Count; i++)
                {
                    if (string.Equals(Messages[i].DedupeKey, item.DedupeKey, StringComparison.OrdinalIgnoreCase))
                    {
                        CancelTtlTimer(Messages[i].Id);
                        Messages[i] = item;
                        updated = true;
                        break;
                    }
                }
            }

            if (!updated)
            {
                Messages.Add(item);
                while (Messages.Count > max)
                {
                    var evicted = Messages[0];
                    CancelTtlTimer(evicted.Id);
                    Messages.RemoveAt(0);
                }
            }

            if (item.TtlSeconds is > 0)
            {
                ScheduleTtlRemoval(item.Id, item.TtlSeconds.Value);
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

        return new EnqueueResult(item, updated);
    }

    public List<MessageItem> Query(string? level = null, string? category = null, string? source = null, int? limit = null)
    {
        List<MessageItem> snapshot = _dispatcher.CheckAccess()
            ? [.. Messages]
            : _dispatcher.Invoke(() => new List<MessageItem>(Messages));

        IEnumerable<MessageItem> query = snapshot;

        if (!string.IsNullOrWhiteSpace(level))
        {
            var normalizedLevel = MessageItem.NormalizeLevel(level);
            query = query.Where(m => string.Equals(m.Level, normalizedLevel, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim();
            query = query.Where(m => string.Equals(m.Category, cat, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(source))
        {
            var src = source.Trim();
            query = query.Where(m => string.Equals(m.Source, src, StringComparison.OrdinalIgnoreCase));
        }

        var result = query.ToList();
        if (limit is > 0 && result.Count > limit.Value)
        {
            result = result.Skip(result.Count - limit.Value).ToList();
        }

        return result;
    }

    public bool RemoveByIdOrKey(string idOrKey)
    {
        if (string.IsNullOrWhiteSpace(idOrKey))
        {
            return false;
        }

        var key = idOrKey.Trim();
        bool RemoveInternal()
        {
            for (var i = Messages.Count - 1; i >= 0; i--)
            {
                var item = Messages[i];
                if (string.Equals(item.Id, key, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(item.DedupeKey) && string.Equals(item.DedupeKey, key, StringComparison.OrdinalIgnoreCase)))
                {
                    CancelTtlTimer(item.Id);
                    Messages.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        return _dispatcher.CheckAccess() ? RemoveInternal() : _dispatcher.Invoke(RemoveInternal);
    }

    public int ClearDisplay(string? level = null, string? category = null, string? source = null)
    {
        var hasFilter = !string.IsNullOrWhiteSpace(level)
                        || !string.IsNullOrWhiteSpace(category)
                        || !string.IsNullOrWhiteSpace(source);

        int ClearInternal()
        {
            if (!hasFilter)
            {
                var count = Messages.Count;
                foreach (var m in Messages)
                {
                    CancelTtlTimer(m.Id);
                }
                Messages.Clear();
                return count;
            }

            var targetLevel = string.IsNullOrWhiteSpace(level) ? null : MessageItem.NormalizeLevel(level);
            var targetCategory = string.IsNullOrWhiteSpace(category) ? null : category.Trim();
            var targetSource = string.IsNullOrWhiteSpace(source) ? null : source.Trim();

            var removed = 0;
            for (var i = Messages.Count - 1; i >= 0; i--)
            {
                var item = Messages[i];
                var match = (targetLevel is null || string.Equals(item.Level, targetLevel, StringComparison.OrdinalIgnoreCase))
                            && (targetCategory is null || string.Equals(item.Category, targetCategory, StringComparison.OrdinalIgnoreCase))
                            && (targetSource is null || string.Equals(item.Source, targetSource, StringComparison.OrdinalIgnoreCase));

                if (match)
                {
                    CancelTtlTimer(item.Id);
                    Messages.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        return _dispatcher.CheckAccess() ? ClearInternal() : _dispatcher.Invoke(ClearInternal);
    }

    public int Count => _dispatcher.CheckAccess()
        ? Messages.Count
        : _dispatcher.Invoke(() => Messages.Count);

    public void CancelAllTtlTimers()
    {
        foreach (var id in _ttlTokens.Keys.ToArray())
        {
            CancelTtlTimer(id);
        }
    }

    private void ScheduleTtlRemoval(string messageId, int ttlSeconds)
    {
        var cts = new CancellationTokenSource();
        if (_ttlTokens.TryGetValue(messageId, out var oldCts))
        {
            oldCts.Cancel();
            oldCts.Dispose();
        }
        _ttlTokens[messageId] = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(ttlSeconds), cts.Token);
                if (!cts.IsCancellationRequested)
                {
                    await _dispatcher.InvokeAsync(() =>
                    {
                        for (var i = 0; i < Messages.Count; i++)
                        {
                            if (Messages[i].Id == messageId)
                            {
                                Messages.RemoveAt(i);
                                break;
                            }
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when message is replaced, removed, or app shuts down
            }
            finally
            {
                if (_ttlTokens.TryRemove(messageId, out var removed) && ReferenceEquals(removed, cts))
                {
                    removed.Dispose();
                }
            }
        });
    }

    private void CancelTtlTimer(string messageId)
    {
        if (_ttlTokens.TryRemove(messageId, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private static string NormalizeText(string? raw, int maxLength)
    {
        var collapsed = MultiLineWhitespaceRegex().Replace(raw ?? string.Empty, " ").Trim();
        return collapsed.Length > maxLength ? collapsed[..maxLength] : collapsed;
    }

    private static string? NormalizeOptionalText(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var normalized = NormalizeText(raw, maxLength);
        return normalized.Length == 0 ? null : normalized;
    }
}
