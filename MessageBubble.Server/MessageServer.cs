using System.Text;
using System.Text.Json;
using MessageBubble.Protocol;
using Microsoft.AspNetCore.Http.Features;

namespace MessageBubble.Server;

public static class MessageServer
{
    public static WebApplication Build(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var builder = WebApplication.CreateSlimBuilder(args);
        if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
        {
            builder.WebHost.UseUrls(EventStream.DefaultServerUrl);
        }
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);
        var app = builder.Build();
        var hub = new BroadcastHub();

        app.MapGet("/api/health", (HttpContext ctx) => Results.Ok(new
        {
            ok = true,
            connectedClients = hub.Count,
            listen = $"{ctx.Request.Scheme}://{ctx.Request.Host}"
        }));
        app.MapPost("/api/messages", (Delegate)((HttpContext ctx) => PublishMessageAsync(ctx, hub)));
        app.MapDelete("/api/messages", () =>
        {
            hub.Publish(ToFrame(new MessageEvent(MessageEvent.Clear)));
            return Results.Ok(new { ok = true });
        });
        app.MapGet(MessageEvent.StreamPath, (HttpContext ctx) => StreamAsync(ctx, hub, app.Lifetime.ApplicationStopping));
        return app;
    }

    private static string ToFrame(MessageEvent messageEvent) => $"data: {messageEvent.ToJson()}\n\n";

    private static async Task<IResult> PublishMessageAsync(HttpContext ctx, BroadcastHub hub)
    {
        string? message = null;
        string? level = null;
        string? type = null;
        string? color = null;

        var contentType = ctx.Request.ContentType ?? string.Empty;
        using var ms = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
        var rawBytes = ms.ToArray();
        var bodyText = DecodeRequestBody(rawBytes, contentType).TrimStart('\uFEFF');

        if (string.IsNullOrWhiteSpace(bodyText))
        {
            // 兼容无请求体的旧调用。
            if (ctx.Request.Query.TryGetValue("message", out var qMsg))
            {
                message = qMsg.ToString();
            }
            if (ctx.Request.Query.TryGetValue("level", out var qLvl))
            {
                level = qLvl.ToString();
            }
            type = ctx.Request.Query["type"].ToString();
            color = ctx.Request.Query["color"].ToString();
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
                    level = TryGetString(root, "level");
                    type = TryGetString(root, "type");
                    color = TryGetString(root, "color");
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

        var messageItem = BubbleMessage.Create(message, level, ctx.Connection.RemoteIpAddress?.ToString(), color, type);
        hub.Publish(ToFrame(new MessageEvent(MessageEvent.Show, messageItem)));
        return Results.Ok(new { ok = true, id = messageItem.Id, timestamp = messageItem.Timestamp.ToString("O") });
    }

    private static async Task StreamAsync(HttpContext ctx, BroadcastHub hub, CancellationToken stoppingToken)
    {
        ctx.Response.ContentType = "text/event-stream; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-cache, no-transform";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        using var subscriber = hub.Subscribe();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, stoppingToken);
        var token = lifetime.Token;

        async Task WriteFrameAsync(string frame)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await ctx.Response.WriteAsync(frame, timeout.Token);
            await ctx.Response.Body.FlushAsync(timeout.Token);
        }

        try
        {
            await WriteFrameAsync(": connected\n\n");
            while (!token.IsCancellationRequested && !subscriber.IsDisconnected)
            {
                using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(token);
                heartbeat.CancelAfter(TimeSpan.FromSeconds(15));
                string frame;
                try
                {
                    frame = await subscriber.Queue.Reader.ReadAsync(heartbeat.Token);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    frame = ": heartbeat\n\n";
                }

                if (!subscriber.IsDisconnected)
                {
                    await WriteFrameAsync(frame);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 请求结束、服务停止或写入超时。
        }
        catch (System.Threading.Channels.ChannelClosedException) when (subscriber.IsDisconnected)
        {
            // 慢客户端的队列已满。
        }
        catch (IOException)
        {
            // 订阅连接已断开。
        }
        finally
        {
            if (subscriber.IsDisconnected || !token.IsCancellationRequested)
            {
                ctx.Abort();
            }
        }
    }

    private static string DecodeRequestBody(byte[] rawBytes, string contentType)
    {
        if (rawBytes.Length == 0)
        {
            return string.Empty;
        }

        // 优先使用 Content-Type 指定的编码。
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
                    // 编码不可用时继续自动检测。
                }
            }
        }

        // 严格校验 UTF-8，兼容旧 Windows 调用方的 GBK。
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
}
