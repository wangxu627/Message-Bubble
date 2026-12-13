using System.Text;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;

namespace MessageBubble.Models;

public sealed class MessageItem
{
    private static readonly SolidColorBrush DebugBrush = CreateFrozenBrush(0xFF, 0x9C, 0xA3, 0xAF);
    private static readonly SolidColorBrush InfoBrush = CreateFrozenBrush(0xFF, 0xF3, 0xF4, 0xF6);
    private static readonly SolidColorBrush SuccessBrush = CreateFrozenBrush(0xFF, 0x4A, 0xDE, 0x80);
    private static readonly SolidColorBrush WarnBrush = CreateFrozenBrush(0xFF, 0xFB, 0xBF, 0x24);
    private static readonly SolidColorBrush ErrorBrush = CreateFrozenBrush(0xFF, 0xF8, 0x71, 0x71);
    private static readonly SolidColorBrush CriticalBrush = CreateFrozenBrush(0xFF, 0xFD, 0xA4, 0xAF);

    private static readonly SolidColorBrush DebugBadgeBg = CreateFrozenBrush(0x33, 0x9C, 0xA3, 0xAF);
    private static readonly SolidColorBrush InfoBadgeBg = CreateFrozenBrush(0x26, 0x93, 0xC5, 0xFD);
    private static readonly SolidColorBrush SuccessBadgeBg = CreateFrozenBrush(0x2E, 0x4A, 0xDE, 0x80);
    private static readonly SolidColorBrush WarnBadgeBg = CreateFrozenBrush(0x33, 0xFB, 0xBF, 0x24);
    private static readonly SolidColorBrush ErrorBadgeBg = CreateFrozenBrush(0x33, 0xF8, 0x71, 0x71);
    private static readonly SolidColorBrush CriticalBadgeBg = CreateFrozenBrush(0x55, 0xEF, 0x44, 0x44);

    private static readonly SolidColorBrush CriticalRowBg = CreateFrozenBrush(0x2B, 0xE1, 0x1D, 0x48);
    private static readonly SolidColorBrush TransparentRowBg = CreateFrozenBrush(0x00, 0x00, 0x00, 0x00);

    public required string Id { get; init; }
    public required DateTime Timestamp { get; init; }
    public required string Message { get; init; }
    public required string Level { get; init; }
    public required string SourceIp { get; init; }
    public string? Title { get; init; }
    public string? Category { get; init; }
    public string? Source { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public int? TtlSeconds { get; init; }
    public string? DedupeKey { get; init; }

    [JsonIgnore]
    public string TimeText => $"[{Timestamp:HH:mm:ss}]";

    [JsonIgnore]
    public string LevelTag => Level switch
    {
        "debug" => "DBG",
        "success" => "OK",
        "warn" => "WRN",
        "error" => "ERR",
        "critical" => "CRT",
        _ => "INF"
    };

    [JsonIgnore]
    public System.Windows.Media.Brush LevelBrush => Level switch
    {
        "debug" => DebugBrush,
        "success" => SuccessBrush,
        "warn" => WarnBrush,
        "error" => ErrorBrush,
        "critical" => CriticalBrush,
        _ => InfoBrush
    };

    [JsonIgnore]
    public System.Windows.Media.Brush LevelBadgeBackground => Level switch
    {
        "debug" => DebugBadgeBg,
        "success" => SuccessBadgeBg,
        "warn" => WarnBadgeBg,
        "error" => ErrorBadgeBg,
        "critical" => CriticalBadgeBg,
        _ => InfoBadgeBg
    };

    [JsonIgnore]
    public System.Windows.Media.Brush RowBackground => Level == "critical" ? CriticalRowBg : TransparentRowBg;

    [JsonIgnore]
    public System.Windows.FontWeight MessageFontWeight => Level == "critical" ? FontWeights.SemiBold : FontWeights.Normal;

    [JsonIgnore]
    public string DisplayText
    {
        get
        {
            var sb = new StringBuilder();
            var origin = !string.IsNullOrWhiteSpace(Source)
                ? Source
                : (!string.IsNullOrWhiteSpace(Category) ? Category : null);

            if (!string.IsNullOrWhiteSpace(origin))
            {
                sb.Append('[').Append(origin).Append("] ");
            }

            if (!string.IsNullOrWhiteSpace(Title))
            {
                sb.Append(Title).Append(" - ");
            }

            sb.Append(Message);
            return sb.ToString();
        }
    }

    [JsonIgnore]
    public string ToolTipText
    {
        get
        {
            var sb = new StringBuilder();
            sb.AppendLine($"时间: {Timestamp:yyyy-MM-dd HH:mm:ss.fff}  |  级别: {Level.ToUpperInvariant()} ({LevelTag})");
            if (!string.IsNullOrWhiteSpace(Category))
            {
                sb.AppendLine($"分类: {Category}");
            }
            if (!string.IsNullOrWhiteSpace(Source))
            {
                sb.AppendLine($"来源: {Source} ({SourceIp})");
            }
            else
            {
                sb.AppendLine($"来源 IP: {SourceIp}");
            }
            if (!string.IsNullOrWhiteSpace(Title))
            {
                sb.AppendLine($"标题: {Title}");
            }
            if (Tags.Count > 0)
            {
                sb.AppendLine($"标签: {string.Join(", ", Tags)}");
            }
            if (TtlSeconds is > 0)
            {
                sb.AppendLine($"TTL: {TtlSeconds}s");
            }
            if (!string.IsNullOrWhiteSpace(DedupeKey))
            {
                sb.AppendLine($"去重键: {DedupeKey}");
            }
            sb.AppendLine($"ID: {Id}");
            sb.Append("内容: ").Append(Message);
            return sb.ToString();
        }
    }

    public static string NormalizeLevel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "info";
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "debug" or "dbg" or "trace" => "debug",
            "success" or "ok" or "pass" => "success",
            "warn" or "warning" => "warn",
            "error" or "err" or "danger" or "fail" => "error",
            "critical" or "fatal" or "alert" or "emergency" => "critical",
            _ => "info"
        };
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
