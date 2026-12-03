using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace MessageBubble.Protocol;

public static class EventStream
{
    public const string DefaultServerUrl = "http://127.0.0.1:18520";

    public static bool TryGetServerUri(string? address, out Uri uri)
    {
        if (Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var parsed)
            && parsed.Scheme is "http" or "https" && parsed.Host.Length > 0
            && parsed.AbsolutePath == "/" && parsed.UserInfo.Length == 0
            && parsed.Query.Length == 0 && parsed.Fragment.Length == 0)
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    public static async IAsyncEnumerable<MessageEvent> ReadAsync(HttpClient client, Uri server,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(server, MessageEvent.StreamPath));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
        {
            throw new IOException("服务器未返回 SSE 消息流。");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        MessageEvent? pending = null;
        while (true)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            var line = await reader.ReadLineAsync(timeout.Token);
            if (line is null)
            {
                yield break;
            }

            // 服务端约定每个 SSE 事件只有一行 JSON；只交付以空行结束的完整事件。
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                try
                {
                    pending = MessageEvent.FromJson(line[5..]);
                }
                catch (JsonException)
                {
                    pending = null;
                }
            }
            else if (line.Length == 0 && pending is not null)
            {
                var complete = pending;
                pending = null;
                yield return complete;
            }
        }
    }
}
