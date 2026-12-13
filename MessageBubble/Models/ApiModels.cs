namespace MessageBubble.Models;

public sealed class MessagePushRequest
{
    public string? Message { get; set; }
    public string? Text { get; set; }
    public string? Content { get; set; }
    public string? Level { get; set; }
    public string? Type { get; set; }
    public string? Severity { get; set; }
    public string? Title { get; set; }
    public string? Category { get; set; }
    public string? Source { get; set; }
    public string? App { get; set; }
    public List<string>? Tags { get; set; }
    public int? TtlSeconds { get; set; }
    public int? Ttl { get; set; }
    public string? DedupeKey { get; set; }
}

public sealed class MessageInput
{
    public required string Message { get; init; }
    public string? Level { get; init; }
    public string? Title { get; init; }
    public string? Category { get; init; }
    public string? Source { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
    public int? TtlSeconds { get; init; }
    public string? DedupeKey { get; init; }
}

public sealed record EnqueueResult(MessageItem Item, bool Updated);

public sealed class WindowDockRequest
{
    public string? Edge { get; set; }
    public bool? AutoHide { get; set; }
    public bool? Expanded { get; set; }
    public bool? Visible { get; set; }
}

public sealed record WindowDockStatus(
    string DockEdge,
    bool AutoHide,
    bool IsCollapsed,
    bool IsVisible,
    double Left,
    double Top,
    double Width,
    double Height);
