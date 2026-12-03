using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace MessageBubble.Services;

public sealed class ApiHostService : IAsyncDisposable
{
    private readonly MessageStore _messageStore;
    private readonly LogService _logService;
    private WebApplication? _app;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string CurrentUrl { get; private set; } = string.Empty;
    public bool IsRunning => _app is not null;

    static ApiHostService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public ApiHostService(MessageStore messageStore, LogService logService)
    {
        _messageStore = messageStore;
        _logService = logService;
    }

    private static string DecodeRequestBody(byte[] rawBytes, string contentType)
    {
        if (rawBytes.Length == 0)
        {
            return string.Empty;
        }

        // Check explicit charset in Content-Type header first
        var charsetIdx = contentType.IndexOf("charset=", StringComparison.OrdinalIgnoreCase);
        if (charsetIdx >= 0)
        {
            var charset = contentType[(charsetIdx + 8)..].Split(';')[0].Trim().Trim('"');
            if (!string.IsNullOrEmpty(charset) && !charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase) && !charset.Equals("utf8", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    return Encoding.GetEncoding(charset).GetString(rawBytes);
                }
                catch
                {
                    // Fall through to UTF-8 / GBK detection
                }
            }
        }

        // Strict UTF-8 validation first; fallback to GBK (CP936) for Windows legacy clients (e.g. curl/cmd without UTF-8)
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(rawBytes);
        }
        catch (DecoderFallbackException)
        {
            try
            {
                return Encoding.GetEncoding(936).GetString(rawBytes);
            }
            catch
            {
                return Encoding.UTF8.GetString(rawBytes);
            }
        }
    }

    public async Task StartAsync(string host, int port)
    {
        await _gate.WaitAsync();
        try
        {
            await StopInternalAsync();

            var url = $"http://{host}:{port}";
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls(url);

            var app = builder.Build();

            app.MapGet("/api/health", () => Results.Ok(new
            {
                ok = true,
                displayedCount = _messageStore.Count,
                listen = url
            }));

            app.MapPost("/api/messages", async (HttpContext ctx) =>
            {
                string? message = null;
                string? level = null;

                var contentType = ctx.Request.ContentType ?? string.Empty;
                using var ms = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(ms);
                var rawBytes = ms.ToArray();
                var bodyText = DecodeRequestBody(rawBytes, contentType);

                if (string.IsNullOrWhiteSpace(bodyText))
                {
                    // Also allow query string fallback: POST /api/messages?message=hello
                    if (ctx.Request.Query.TryGetValue("message", out var qMsg))
                    {
                        message = qMsg.ToString();
                    }
                    if (ctx.Request.Query.TryGetValue("level", out var qLvl))
                    {
                        level = qLvl.ToString();
                    }
                }
                else if (contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase)
                         || bodyText.TrimStart().StartsWith('{'))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(bodyText);
                        var root = doc.RootElement;
                        if (root.ValueKind == JsonValueKind.Object)
                        {
                            message = TryGetString(root, "message")
                                      ?? TryGetString(root, "text")
                                      ?? TryGetString(root, "content");
                            level = TryGetString(root, "level")
                                    ?? TryGetString(root, "type");
                        }
                    }
                    catch (JsonException)
                    {
                        if (contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
                        {
                            return Results.BadRequest(new { ok = false, error = "Invalid JSON payload." });
                        }
                        message = bodyText;
                    }
                }
                else
                {
                    message = bodyText;
                }

                if (string.IsNullOrWhiteSpace(message))
                {
                    return Results.BadRequest(new { ok = false, error = "Field 'message' is required and cannot be empty." });
                }

                var remoteIp = ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
                var created = _messageStore.Enqueue(message, level, remoteIp);

                return Results.Ok(new
                {
                    ok = true,
                    id = created.Id,
                    timestamp = created.Timestamp.ToString("O")
                });
            });

            app.MapDelete("/api/messages", () =>
            {
                _messageStore.ClearDisplay();
                return Results.Ok(new { ok = true });
            });

            await app.StartAsync();
            _app = app;
            CurrentUrl = url;
            _logService.WriteSystem($"API Server listening on {url}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string? TryGetString(JsonElement obj, string propName)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase))
            {
                return prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    _ => prop.Value.ToString()
                };
            }
        }
        return null;
    }

    private async Task StopInternalAsync()
    {
        if (_app is not null)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await _app.StopAsync(cts.Token);
            }
            catch
            {
                // Ignore shutdown timeout
            }
            await _app.DisposeAsync();
            _app = null;
            CurrentUrl = string.Empty;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await StopInternalAsync();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}
