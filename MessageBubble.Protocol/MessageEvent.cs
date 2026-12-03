using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MessageBubble.Protocol;

public sealed record MessageEvent(string Action, BubbleMessage? Message = null)
{
    public const string StreamPath = "/api/events";
    public const string Show = "message";
    public const string Clear = "clear";
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    internal static MessageEvent? FromJson(string json) => JsonSerializer.Deserialize<MessageEvent>(json, JsonOptions);
}

public sealed partial record BubbleMessage(
    string Id, DateTimeOffset Timestamp, string Text, string Level, string SourceIp, string? Color, string Type)
{
    public const string DefaultType = "default";

    public static BubbleMessage Create(string text, string? level, string? sourceIp, string? color, string? type)
    {
        var normalizedType = string.IsNullOrWhiteSpace(type) ? DefaultType : type.Trim();
        var legacyLevel = normalizedType.ToLowerInvariant();
        var normalizedLevel = string.IsNullOrWhiteSpace(level)
            ? legacyLevel is "warn" or "warning" or "error" or "err" or "danger" or "success" or "ok"
                ? legacyLevel : "info"
            : level.Trim().ToLowerInvariant();

        return new BubbleMessage(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow,
            LineBreaks().Replace(text, " ").Trim(), normalizedLevel, sourceIp ?? "127.0.0.1",
            NormalizeColor(color), normalizedType);
    }

    public bool IsExcluded(IEnumerable<string> excludedTypes) =>
        excludedTypes.Contains(Type, StringComparer.OrdinalIgnoreCase);

    public uint TextRgb => Level switch
    {
        _ when Color is { Length: 7 } && uint.TryParse(Color.AsSpan(1), NumberStyles.HexNumber,
            CultureInfo.InvariantCulture, out var rgb) && Color[0] == '#' => rgb,
        "warn" or "warning" => 0xFBBF24,
        "error" or "err" or "danger" => 0xF87171,
        "success" or "ok" => 0x4ADE80,
        _ => 0xF3F4F6
    };

    private static string? NormalizeColor(string? color)
    {
        color = color?.Trim();
        return color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit)
            ? color.ToUpperInvariant() : null;
    }

    [GeneratedRegex(@"[\r\n\t]+")]
    private static partial Regex LineBreaks();
}
