using System.IO;
using System.Text;
using System.Text.Json;
using MessageBubble.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace MessageBubble.Services;

public sealed class ApiHostService : IAsyncDisposable
{
    public const string ApiVersion = "v1";
    public const string ServiceVersion = "1.1.0";
    public const int MaxBatchSize = 50;

    private static readonly string[] SupportedLevels = ["debug", "info", "success", "warn", "error", "critical"];
    private static readonly string[] SuggestedCategories = ["general", "build", "monitor", "network", "security", "deploy", "chat", "task"];

    private readonly MessageStore _messageStore;
    private readonly LogService _logService;
    private readonly ConfigService _configService;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WebApplication? _app;
    private DateTime _startedAtUtc = DateTime.UtcNow;

    public Func<WindowDockRequest?, WindowDockStatus>? DockControlHandler { get; set; }
    public string CurrentUrl { get; private set; } = string.Empty;
    public bool IsRunning => _app is not null;

    static ApiHostService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public ApiHostService(MessageStore messageStore, LogService logService, ConfigService configService)
    {
        _messageStore = messageStore;
        _logService = logService;
        _configService = configService;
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
            _startedAtUtc = DateTime.UtcNow;

            // Optional API key protection when configured in config.json / Settings
            app.Use(async (ctx, next) =>
            {
                var configuredKey = _configService.Current.ApiKey;
                if (!string.IsNullOrWhiteSpace(configuredKey) && !IsPublicPath(ctx.Request.Path.Value))
                {
                    if (!IsAuthorized(ctx.Request, configuredKey))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        await ctx.Response.WriteAsJsonAsync(new
                        {
                            ok = false,
                            errorCode = "UNAUTHORIZED",
                            error = "Missing or invalid API key."
                        });
                        return;
                    }
                }

                await next();
            });

            MapDualRoute(app.MapGet, "/api/health", () => HandleHealth(url));
            MapDualRoute(app.MapGet, "/api/info", () => HandleInfo(url));
            MapDualRoute(app.MapGet, "/api/openapi.json", () => Results.Text(OpenApiSpecProvider.GetOpenApiJson(url), "application/json; charset=utf-8"));
            MapDualRoute(app.MapGet, "/api/messages", (HttpContext ctx) => HandleGetMessages(ctx));
            MapDualRoute(app.MapPost, "/api/messages", (HttpContext ctx) => HandlePostMessageAsync(ctx));
            MapDualRoute(app.MapPost, "/api/messages/batch", (HttpContext ctx) => HandlePostBatchAsync(ctx));
            MapDualRoute(app.MapDelete, "/api/messages", (HttpContext ctx) => HandleDeleteMessages(ctx));
            MapDualRoute(app.MapDelete, "/api/messages/{id}", (string id) => HandleDeleteMessageById(id));
            MapDualRoute(app.MapGet, "/api/window/dock", () => HandleDock(null));
            MapDualRoute(app.MapPost, "/api/window/dock", (HttpContext ctx) => HandleDockPostAsync(ctx));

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

    private IResult HandleHealth(string url)
    {
        var dock = DockControlHandler?.Invoke(null);
        var cfg = _configService.Current;
        return Results.Ok(new
        {
            ok = true,
            service = "MessageBubble",
            version = ServiceVersion,
            apiVersion = ApiVersion,
            displayedCount = _messageStore.Count,
            maxMessages = cfg.MaxMessages,
            listen = url,
            dockEdge = dock?.DockEdge ?? cfg.DockEdge.ToString().ToLowerInvariant(),
            autoHide = dock?.AutoHide ?? cfg.AutoHideWhenDocked,
            isCollapsed = dock?.IsCollapsed ?? false,
            uptimeSeconds = Math.Round((DateTime.UtcNow - _startedAtUtc).TotalSeconds, 1),
            timestamp = DateTimeOffset.Now.ToString("O")
        });
    }

    private IResult HandleInfo(string url)
    {
        return Results.Ok(new
        {
            ok = true,
            service = "MessageBubble",
            version = ServiceVersion,
            apiVersion = ApiVersion,
            authRequired = !string.IsNullOrWhiteSpace(_configService.Current.ApiKey),
            levels = SupportedLevels,
            categories = SuggestedCategories,
            limits = new
            {
                maxMessageLength = MessageStore.MaxMessageLength,
                maxBatchSize = MaxBatchSize,
                maxMessages = _configService.Current.MaxMessages,
                maxTtlSeconds = MessageStore.MaxTtlSeconds
            },
            openApiUrl = $"{url}/api/openapi.json",
            endpoints = new[]
            {
                "GET /api/health",
                "GET /api/info",
                "GET /api/openapi.json",
                "GET /api/messages",
                "POST /api/messages",
                "POST /api/messages/batch",
                "DELETE /api/messages",
                "DELETE /api/messages/{id}",
                "GET /api/window/dock",
                "POST /api/window/dock"
            }
        });
    }

    private IResult HandleGetMessages(HttpContext ctx)
    {
        var level = GetQueryString(ctx, "level");
        var category = GetQueryString(ctx, "category");
        var source = GetQueryString(ctx, "source");
        int? limit = int.TryParse(GetQueryString(ctx, "limit"), out var parsedLimit) && parsedLimit > 0
            ? Math.Min(parsedLimit, 100)
            : null;

        var items = _messageStore.Query(level, category, source, limit);
        return Results.Ok(new
        {
            ok = true,
            count = items.Count,
            totalDisplayed = _messageStore.Count,
            items = items.Select(ToResponseDto)
        });
    }

    private async Task<IResult> HandlePostMessageAsync(HttpContext ctx)
    {
        var contentType = ctx.Request.ContentType ?? string.Empty;
        var bodyText = await ReadDecodedBodyAsync(ctx.Request);

        MessageInput? input;
        string? errorCode;
        string? errorMessage;

        if (string.IsNullOrWhiteSpace(bodyText))
        {
            input = ParseInputFromQuery(ctx.Request.Query);
            if (input is null)
            {
                return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_PAYLOAD", "Field 'message' is required and cannot be empty.");
            }
        }
        else if (contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase)
                 || bodyText.TrimStart().StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(bodyText);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_PAYLOAD", "JSON body must be an object.");
                }

                (input, errorCode, errorMessage) = ParseMessageElement(doc.RootElement, ctx.Request.Query);
                if (input is null)
                {
                    return ErrorResult(StatusCodes.Status400BadRequest, errorCode ?? "INVALID_PAYLOAD", errorMessage ?? "Invalid message payload.");
                }
            }
            catch (JsonException)
            {
                if (contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
                {
                    return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_JSON", "Invalid JSON payload.");
                }

                input = new MessageInput
                {
                    Message = bodyText,
                    Level = GetQueryString(ctx, "level"),
                    Category = GetQueryString(ctx, "category"),
                    Source = GetQueryString(ctx, "source"),
                    Title = GetQueryString(ctx, "title")
                };
            }
        }
        else
        {
            input = new MessageInput
            {
                Message = bodyText,
                Level = GetQueryString(ctx, "level"),
                Category = GetQueryString(ctx, "category"),
                Source = GetQueryString(ctx, "source"),
                Title = GetQueryString(ctx, "title"),
                DedupeKey = GetQueryString(ctx, "dedupeKey"),
                TtlSeconds = ParseOptionalPositiveInt(GetQueryString(ctx, "ttlSeconds") ?? GetQueryString(ctx, "ttl"))
            };
        }

        if (string.IsNullOrWhiteSpace(input.Message))
        {
            return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_PAYLOAD", "Field 'message' is required and cannot be empty.");
        }

        if (input.Message.Length > MessageStore.MaxMessageLength)
        {
            return ErrorResult(StatusCodes.Status400BadRequest, "MESSAGE_TOO_LONG", $"Field 'message' exceeds maximum length of {MessageStore.MaxMessageLength} characters.");
        }

        var remoteIp = ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
        var result = _messageStore.Enqueue(input, remoteIp);

        return Results.Ok(new
        {
            ok = true,
            id = result.Item.Id,
            timestamp = result.Item.Timestamp.ToString("O"),
            level = result.Item.Level,
            category = result.Item.Category,
            source = result.Item.Source,
            updated = result.Updated
        });
    }

    private async Task<IResult> HandlePostBatchAsync(HttpContext ctx)
    {
        var bodyText = await ReadDecodedBodyAsync(ctx.Request);
        if (string.IsNullOrWhiteSpace(bodyText))
        {
            return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_PAYLOAD", "Batch payload cannot be empty.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(bodyText);
        }
        catch (JsonException)
        {
            return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_JSON", "Invalid JSON payload.");
        }

        using (doc)
        {
            JsonElement arrayElement;
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                arrayElement = doc.RootElement;
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object
                     && (TryGetProperty(doc.RootElement, "items", out arrayElement) || TryGetProperty(doc.RootElement, "messages", out arrayElement))
                     && arrayElement.ValueKind == JsonValueKind.Array)
            {
                // Valid wrapped batch
            }
            else
            {
                return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_PAYLOAD", "Batch body must be a JSON array or an object containing an 'items' array.");
            }

            var totalCount = arrayElement.GetArrayLength();
            if (totalCount == 0 || totalCount > MaxBatchSize)
            {
                return ErrorResult(StatusCodes.Status400BadRequest, "BATCH_SIZE_INVALID", $"Batch must contain between 1 and {MaxBatchSize} items.");
            }

            var remoteIp = ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
            var results = new List<object>(totalCount);
            var accepted = 0;
            var failed = 0;
            var index = 0;

            foreach (var elem in arrayElement.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                {
                    failed++;
                    results.Add(new { index, ok = false, errorCode = "INVALID_PAYLOAD", error = "Item must be a JSON object." });
                    index++;
                    continue;
                }

                var (input, errCode, errMsg) = ParseMessageElement(elem, null);
                if (input is null)
                {
                    failed++;
                    results.Add(new { index, ok = false, errorCode = errCode ?? "INVALID_PAYLOAD", error = errMsg ?? "Invalid item." });
                    index++;
                    continue;
                }

                var enqueued = _messageStore.Enqueue(input, remoteIp);
                accepted++;
                results.Add(new
                {
                    index,
                    ok = true,
                    id = enqueued.Item.Id,
                    timestamp = enqueued.Item.Timestamp.ToString("O"),
                    level = enqueued.Item.Level,
                    updated = enqueued.Updated
                });
                index++;
            }

            return Results.Ok(new
            {
                ok = true,
                accepted,
                failed,
                items = results
            });
        }
    }

    private IResult HandleDeleteMessages(HttpContext ctx)
    {
        var level = GetQueryString(ctx, "level");
        var category = GetQueryString(ctx, "category");
        var source = GetQueryString(ctx, "source");
        var removedCount = _messageStore.ClearDisplay(level, category, source);
        return Results.Ok(new { ok = true, removedCount });
    }

    private IResult HandleDeleteMessageById(string id)
    {
        var removed = _messageStore.RemoveByIdOrKey(id);
        return removed
            ? Results.Ok(new { ok = true, id })
            : ErrorResult(StatusCodes.Status404NotFound, "NOT_FOUND", $"Message '{id}' not found.");
    }

    private IResult HandleDock(WindowDockRequest? request)
    {
        if (DockControlHandler is null)
        {
            return ErrorResult(StatusCodes.Status503ServiceUnavailable, "WINDOW_UNAVAILABLE", "Window controller is not initialized.");
        }

        var status = DockControlHandler(request);
        return Results.Ok(new
        {
            ok = true,
            dockEdge = status.DockEdge,
            autoHide = status.AutoHide,
            isCollapsed = status.IsCollapsed,
            isVisible = status.IsVisible,
            left = status.Left,
            top = status.Top,
            width = status.Width,
            height = status.Height
        });
    }

    private async Task<IResult> HandleDockPostAsync(HttpContext ctx)
    {
        var bodyText = await ReadDecodedBodyAsync(ctx.Request);
        WindowDockRequest? req = null;

        if (!string.IsNullOrWhiteSpace(bodyText))
        {
            try
            {
                using var doc = JsonDocument.Parse(bodyText);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_PAYLOAD", "JSON body must be an object.");
                }

                var edgeStr = TryGetString(doc.RootElement, "edge") ?? TryGetString(doc.RootElement, "dockEdge");
                if (!string.IsNullOrWhiteSpace(edgeStr) && !Enum.TryParse<DockEdge>(edgeStr.Trim(), ignoreCase: true, out _))
                {
                    return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_DOCK_EDGE", "Field 'edge' must be one of: none, left, right, top, bottom.");
                }

                req = new WindowDockRequest
                {
                    Edge = edgeStr,
                    AutoHide = TryGetBool(doc.RootElement, "autoHide"),
                    Expanded = TryGetBool(doc.RootElement, "expanded"),
                    Visible = TryGetBool(doc.RootElement, "visible")
                };
            }
            catch (JsonException)
            {
                return ErrorResult(StatusCodes.Status400BadRequest, "INVALID_JSON", "Invalid JSON payload.");
            }
        }

        return HandleDock(req);
    }

    private static (MessageInput? Input, string? ErrorCode, string? ErrorMessage) ParseMessageElement(JsonElement root, IQueryCollection? query)
    {
        var message = TryGetString(root, "message")
                      ?? TryGetString(root, "text")
                      ?? TryGetString(root, "content");

        if (string.IsNullOrWhiteSpace(message))
        {
            return (null, "INVALID_PAYLOAD", "Field 'message' is required and cannot be empty.");
        }

        if (message.Length > MessageStore.MaxMessageLength)
        {
            return (null, "MESSAGE_TOO_LONG", $"Field 'message' exceeds maximum length of {MessageStore.MaxMessageLength} characters.");
        }

        var (ttlSeconds, ttlError) = TryGetTtl(root);
        if (ttlError is not null)
        {
            return (null, "INVALID_TTL", ttlError);
        }

        var level = TryGetString(root, "level")
                    ?? TryGetString(root, "type")
                    ?? TryGetString(root, "severity")
                    ?? (query is not null ? GetQueryValue(query, "level") : null);

        var title = TryGetString(root, "title");
        var category = TryGetString(root, "category") ?? (query is not null ? GetQueryValue(query, "category") : null);
        var source = TryGetString(root, "source")
                     ?? TryGetString(root, "app")
                     ?? (query is not null ? GetQueryValue(query, "source") : null);
        var dedupeKey = TryGetString(root, "dedupeKey");
        var tags = TryGetStringArray(root, "tags");

        return (new MessageInput
        {
            Message = message,
            Level = level,
            Title = title,
            Category = category,
            Source = source,
            Tags = tags,
            TtlSeconds = ttlSeconds,
            DedupeKey = dedupeKey
        }, null, null);
    }

    private static MessageInput? ParseInputFromQuery(IQueryCollection query)
    {
        var message = GetQueryValue(query, "message") ?? GetQueryValue(query, "text");
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        return new MessageInput
        {
            Message = message,
            Level = GetQueryValue(query, "level") ?? GetQueryValue(query, "type"),
            Title = GetQueryValue(query, "title"),
            Category = GetQueryValue(query, "category"),
            Source = GetQueryValue(query, "source") ?? GetQueryValue(query, "app"),
            DedupeKey = GetQueryValue(query, "dedupeKey"),
            TtlSeconds = ParseOptionalPositiveInt(GetQueryValue(query, "ttlSeconds") ?? GetQueryValue(query, "ttl"))
        };
    }

    private static object ToResponseDto(MessageItem item) => new
    {
        id = item.Id,
        timestamp = item.Timestamp.ToString("O"),
        level = item.Level,
        title = item.Title,
        category = item.Category,
        source = item.Source,
        tags = item.Tags,
        ttlSeconds = item.TtlSeconds,
        dedupeKey = item.DedupeKey,
        sourceIp = item.SourceIp,
        message = item.Message
    };

    private static void MapDualRoute(Func<string, Delegate, RouteHandlerBuilder> mapFn, string route, Delegate handler)
    {
        mapFn(route, handler);
        if (route.StartsWith("/api/", StringComparison.Ordinal))
        {
            mapFn("/api/v1/" + route["/api/".Length..], handler);
        }
    }

    private static bool IsPublicPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.Equals("/api/health", StringComparison.OrdinalIgnoreCase)
               || path.Equals("/api/v1/health", StringComparison.OrdinalIgnoreCase)
               || path.Equals("/api/openapi.json", StringComparison.OrdinalIgnoreCase)
               || path.Equals("/api/v1/openapi.json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAuthorized(HttpRequest request, string expectedKey)
    {
        if (request.Headers.TryGetValue("X-API-Key", out var apiKeyHeader)
            && string.Equals(apiKeyHeader.ToString().Trim(), expectedKey, StringComparison.Ordinal))
        {
            return true;
        }

        if (request.Headers.TryGetValue("Authorization", out var authHeader))
        {
            var raw = authHeader.ToString().Trim();
            if (raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = raw[7..].Trim();
                return string.Equals(token, expectedKey, StringComparison.Ordinal);
            }
        }

        return false;
    }

    private static IResult ErrorResult(int statusCode, string errorCode, string error)
    {
        return Results.Json(new { ok = false, errorCode, error }, statusCode: statusCode);
    }

    private static async Task<string> ReadDecodedBodyAsync(HttpRequest request)
    {
        var contentType = request.ContentType ?? string.Empty;
        using var ms = new MemoryStream();
        await request.Body.CopyToAsync(ms);
        return DecodeRequestBody(ms.ToArray(), contentType);
    }

    private static string DecodeRequestBody(byte[] rawBytes, string contentType)
    {
        if (rawBytes.Length == 0)
        {
            return string.Empty;
        }

        var charsetIdx = contentType.IndexOf("charset=", StringComparison.OrdinalIgnoreCase);
        if (charsetIdx >= 0)
        {
            var charset = contentType[(charsetIdx + 8)..].Split(';')[0].Trim().Trim('"');
            if (!string.IsNullOrEmpty(charset)
                && !charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
                && !charset.Equals("utf8", StringComparison.OrdinalIgnoreCase))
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

    private static string? GetQueryString(HttpContext ctx, string key) => GetQueryValue(ctx.Request.Query, key);

    private static string? GetQueryValue(IQueryCollection query, string key)
    {
        if (query.TryGetValue(key, out var value))
        {
            var str = value.ToString();
            return string.IsNullOrWhiteSpace(str) ? null : str;
        }
        return null;
    }

    private static int? ParseOptionalPositiveInt(string? raw)
    {
        return int.TryParse(raw, out var val) && val > 0 ? val : null;
    }

    private static bool TryGetProperty(JsonElement obj, string propName, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement obj, string propName)
    {
        if (!TryGetProperty(obj, propName, out var val))
        {
            return null;
        }

        return val.ValueKind switch
        {
            JsonValueKind.String => val.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => val.ToString()
        };
    }

    private static bool? TryGetBool(JsonElement obj, string propName)
    {
        if (!TryGetProperty(obj, propName, out var val))
        {
            return null;
        }

        return val.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(val.GetString(), out var b) => b,
            _ => null
        };
    }

    private static (int? TtlSeconds, string? Error) TryGetTtl(JsonElement obj)
    {
        if (!TryGetProperty(obj, "ttlSeconds", out var val) && !TryGetProperty(obj, "ttl", out val))
        {
            return (null, null);
        }

        if (val.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return (null, null);
        }

        int parsed;
        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out parsed))
        {
            // parsed
        }
        else if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), out parsed))
        {
            // parsed
        }
        else
        {
            return (null, "Field 'ttlSeconds' must be an integer.");
        }

        if (parsed == 0)
        {
            return (null, null);
        }

        if (parsed < 1 || parsed > MessageStore.MaxTtlSeconds)
        {
            return (null, $"Field 'ttlSeconds' must be between 1 and {MessageStore.MaxTtlSeconds}.");
        }

        return (parsed, null);
    }

    private static List<string>? TryGetStringArray(JsonElement obj, string propName)
    {
        if (!TryGetProperty(obj, propName, out var val) || val.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<string>();
        foreach (var item in val.EnumerateArray())
        {
            var str = item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString();
            if (!string.IsNullOrWhiteSpace(str))
            {
                list.Add(str);
            }
        }
        return list;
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
