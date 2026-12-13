using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MessageBubble.Tester.Models;

namespace MessageBubble.Tester.Services;

public sealed class BubbleApiClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    public event Action<ApiLogEntry>? RequestLogged;

    public string BaseUrl { get; set; } = "http://127.0.0.1:18520";
    public string ApiKey { get; set; } = string.Empty;

    public Task<ApiLogEntry> GetHealthAsync() => SendAsync(HttpMethod.Get, "/api/health");
    public Task<ApiLogEntry> GetInfoAsync() => SendAsync(HttpMethod.Get, "/api/info");
    public Task<ApiLogEntry> GetOpenApiAsync() => SendAsync(HttpMethod.Get, "/api/openapi.json");

    public Task<ApiLogEntry> GetMessagesAsync(string? level = null, string? category = null, string? source = null, int? limit = null)
    {
        var qs = BuildQueryString(
            ("level", level),
            ("category", category),
            ("source", source),
            ("limit", limit?.ToString()));
        return SendAsync(HttpMethod.Get, "/api/messages" + qs);
    }

    public Task<ApiLogEntry> SendMessageJsonAsync(object payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        return SendAsync(HttpMethod.Post, "/api/messages", json, "application/json; charset=utf-8");
    }

    public Task<ApiLogEntry> SendMessagePlainTextAsync(string text, string? level = null, string? category = null, string? source = null, string? title = null)
    {
        var qs = BuildQueryString(
            ("level", level),
            ("category", category),
            ("source", source),
            ("title", title));
        return SendAsync(HttpMethod.Post, "/api/messages" + qs, text, "text/plain; charset=utf-8");
    }

    public Task<ApiLogEntry> SendMessageQueryAsync(string message, string? level = null, string? category = null, string? source = null, string? title = null, int? ttlSeconds = null, string? dedupeKey = null)
    {
        var qs = BuildQueryString(
            ("message", message),
            ("level", level),
            ("category", category),
            ("source", source),
            ("title", title),
            ("ttlSeconds", ttlSeconds is > 0 ? ttlSeconds.ToString() : null),
            ("dedupeKey", dedupeKey));
        return SendAsync(HttpMethod.Post, "/api/messages" + qs);
    }

    public Task<ApiLogEntry> SendBatchAsync(IEnumerable<object> items)
    {
        var json = JsonSerializer.Serialize(new { items }, JsonOptions);
        return SendAsync(HttpMethod.Post, "/api/messages/batch", json, "application/json; charset=utf-8");
    }

    public Task<ApiLogEntry> DeleteMessagesAsync(string? level = null, string? category = null, string? source = null)
    {
        var qs = BuildQueryString(
            ("level", level),
            ("category", category),
            ("source", source));
        return SendAsync(HttpMethod.Delete, "/api/messages" + qs);
    }

    public Task<ApiLogEntry> DeleteMessageByIdAsync(string idOrKey)
    {
        return SendAsync(HttpMethod.Delete, "/api/messages/" + Uri.EscapeDataString(idOrKey));
    }

    public Task<ApiLogEntry> GetDockStatusAsync() => SendAsync(HttpMethod.Get, "/api/window/dock");

    public Task<ApiLogEntry> SetDockAsync(string? edge = null, bool? autoHide = null, bool? expanded = null, bool? visible = null)
    {
        var json = JsonSerializer.Serialize(new
        {
            edge,
            autoHide,
            expanded,
            visible
        }, JsonOptions);
        return SendAsync(HttpMethod.Post, "/api/window/dock", json, "application/json; charset=utf-8");
    }

    private async Task<ApiLogEntry> SendAsync(HttpMethod method, string path, string? body = null, string? mediaType = null)
    {
        var trimmedBase = BaseUrl.Trim().TrimEnd('/');
        var fullUrl = trimmedBase + path;
        var sw = Stopwatch.StartNew();

        using var request = new HttpRequestMessage(method, fullUrl);
        var headersPreview = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(ApiKey))
        {
            request.Headers.Add("X-API-Key", ApiKey.Trim());
            headersPreview.AppendLine($"X-API-Key: {ApiKey.Trim()}");
        }

        if (body is not null)
        {
            var ct = mediaType ?? "application/json; charset=utf-8";
            var pureMediaType = ct.Split(';')[0].Trim();
            request.Content = new StringContent(body, Encoding.UTF8, pureMediaType);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(ct);
            headersPreview.AppendLine($"Content-Type: {ct}");
        }

        int statusCode = 0;
        string responseBody;
        bool success;

        try
        {
            using var response = await _http.SendAsync(request);
            statusCode = (int)response.StatusCode;
            var rawResp = await response.Content.ReadAsStringAsync();
            responseBody = FormatJsonIfPossible(rawResp);
            success = response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            responseBody = $"请求异常: {ex.Message}";
            success = false;
        }

        sw.Stop();

        var entry = new ApiLogEntry
        {
            Timestamp = DateTime.Now,
            Method = method.Method,
            Path = path,
            FullUrl = fullUrl,
            StatusCode = statusCode,
            ElapsedMs = sw.ElapsedMilliseconds,
            Success = success,
            RequestHeadersPreview = headersPreview.ToString().Trim(),
            RequestBody = body ?? string.Empty,
            ResponseBody = responseBody
        };

        RequestLogged?.Invoke(entry);
        return entry;
    }

    private static string BuildQueryString(params (string Key, string? Value)[] pairs)
    {
        var items = new List<string>();
        foreach (var (key, value) in pairs)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                items.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value.Trim())}");
            }
        }
        return items.Count == 0 ? string.Empty : "?" + string.Join("&", items);
    }

    private static string FormatJsonIfPossible(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            return JsonSerializer.Serialize(doc.RootElement, JsonOptions);
        }
        catch
        {
            return raw;
        }
    }

    public void Dispose() => _http.Dispose();
}
