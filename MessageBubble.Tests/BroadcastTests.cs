using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MessageBubble.Protocol;
using MessageBubble.Server;
using Xunit;

namespace MessageBubble.Tests;

public sealed class BroadcastTests
{
    [Fact]
    public async Task ConcurrentPostsReachBothClientsInTheSameOrderAndClearIsBroadcast()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        await using var app = MessageServer.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync(token);
        var url = new Uri(Assert.Single(app.Urls));
        using var http = new HttpClient { BaseAddress = url };
        using var firstConnection = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var secondConnection = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var first = EventStream.ReadAsync(http, url, firstConnection.Token).GetAsyncEnumerator();
        await using var second = EventStream.ReadAsync(http, url, secondConnection.Token).GetAsyncEnumerator();
        var firstEvents = ReadEventsAsync(first, 9);
        var secondEvents = ReadEventsAsync(second, 9);
        try
        {
            await WaitForClientsAsync(http, 2, token);
            var postedIds = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
            {
                using var response = await http.PostAsJsonAsync("/api/messages",
                    new { message = $"消息 {i}", level = "warn", color = "#12ab34", type = "Build" }, token);
                response.EnsureSuccessStatusCode();
                var receipt = await response.Content.ReadFromJsonAsync<JsonElement>(token);
                return receipt.GetProperty("id").GetString();
            }));
            using var clear = await http.DeleteAsync("/api/messages", token);
            clear.EnsureSuccessStatusCode();
            var received = await firstEvents;
            Assert.Equal(received, await secondEvents);
            Assert.Equal(MessageEvent.Clear, received[^1].Action);
            var messages = received[..^1].Select(e => Assert.IsType<BubbleMessage>(e.Message)).ToArray();
            Assert.Equal(postedIds.Order(), messages.Select(m => m.Id).Order());
            Assert.All(messages, m =>
            {
                Assert.Equal("#12AB34", m.Color);
                Assert.Equal(0x12AB34u, m.TextRgb);
                Assert.Equal("warn", m.Level);
                Assert.True(m.IsExcluded(["build"]));
                Assert.False(m.IsExcluded(["heartbeat"]));
            });

            await first.DisposeAsync();
            await WaitForClientsAsync(http, 1, token);
            using var afterDisconnect = await http.PostAsJsonAsync("/api/messages", new { message = "仍在线" }, token);
            afterDisconnect.EnsureSuccessStatusCode();
            var last = Assert.Single(await ReadEventsAsync(second, 1));
            Assert.Equal("仍在线", last.Message?.Text);
        }
        finally
        {
            await firstConnection.CancelAsync();
            await secondConnection.CancelAsync();
            // 等待在途 MoveNext 退出，再释放订阅枚举器。
            try { await Task.WhenAll(firstEvents, secondEvents); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }
    }

    [Fact]
    public async Task OldRequestsStillWorkAndInvalidRequestsDoNotBroadcast()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        await using var app = MessageServer.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync(token);
        var url = new Uri(Assert.Single(app.Urls));
        using var http = new HttpClient { BaseAddress = url };
        await using var stream = EventStream.ReadAsync(http, url, token).GetAsyncEnumerator();
        var events = ReadEventsAsync(stream, 4);
        try
        {
            await WaitForClientsAsync(http, 1, token);
            using var blank = await http.PostAsJsonAsync("/api/messages", new { message = "  " }, token);
            Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
            using var malformed = await http.PostAsync("/api/messages",
                new StringContent("{", Encoding.UTF8, "application/json"), token);
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
            using var oversized = await http.PostAsync("/api/messages", new StringContent(new string('a', 65_537)), token);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);

            using var gbk = await http.PostAsync("/api/messages",
                new ByteArrayContent(Encoding.GetEncoding(936).GetBytes("旧版消息")), token);
            gbk.EnsureSuccessStatusCode();
            using var alias = await http.PostAsJsonAsync("/api/messages", new { text = "旧级别", type = "warning", color = "bad" }, token);
            alias.EnsureSuccessStatusCode();
            using var query = await http.PostAsync("/api/messages?message=query&level=success", null, token);
            query.EnsureSuccessStatusCode();
            using var explicitNulls = await http.PostAsync("/api/messages",
                new StringContent("""{"content":"缺省字段","level":null,"type":" ","color":null}""", Encoding.UTF8, "application/json"), token);
            explicitNulls.EnsureSuccessStatusCode();

            var messages = (await events).Select(e => Assert.IsType<BubbleMessage>(e.Message)).ToArray();
            Assert.Equal(new[] { "旧版消息", "旧级别", "query", "缺省字段" }, messages.Select(m => m.Text));
            Assert.Equal(new[] { "info", "warning", "success", "info" }, messages.Select(m => m.Level));
            Assert.Equal(new[] { "default", "warning", "default", "default" }, messages.Select(m => m.Type));
            Assert.All(messages, m => Assert.Null(m.Color));
            Assert.Equal(0xF3F4F6u, messages[0].TextRgb);
            Assert.Equal(0xFBBF24u, messages[1].TextRgb);
            Assert.Equal(0x4ADE80u, messages[2].TextRgb);
        }
        finally
        {
            await timeout.CancelAsync();
            try { await events; }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public void FullQueueDisconnectsOnlyTheSlowSubscriber()
    {
        var hub = new BroadcastHub();
        using var slow = hub.Subscribe();
        using var active = hub.Subscribe();

        for (var i = 0; i < 80; i++)
        {
            var frame = $"消息 {i}";
            hub.Publish(frame);
            Assert.True(active.Queue.Reader.TryRead(out var received));
            Assert.Equal(frame, received);
        }

        Assert.False(active.IsDisconnected);
        Assert.True(slow.IsDisconnected);
        Assert.Equal(1, hub.Count);
    }

    private static async Task<MessageEvent[]> ReadEventsAsync(IAsyncEnumerator<MessageEvent> stream, int count)
    {
        var events = new MessageEvent[count];
        for (var i = 0; i < events.Length; i++)
        {
            Assert.True(await stream.MoveNextAsync());
            events[i] = stream.Current;
        }
        return events;
    }

    private static async Task WaitForClientsAsync(HttpClient client, int count, CancellationToken token)
    {
        while (true)
        {
            var health = await client.GetFromJsonAsync<JsonElement>("/api/health", token);
            if (health.GetProperty("connectedClients").GetInt32() == count)
            {
                return;
            }
            await Task.Delay(25, token);
        }
    }
}
