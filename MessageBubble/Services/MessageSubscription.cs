using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using MessageBubble.Protocol;

namespace MessageBubble.Services;

// 生命周期由 WPF 调度线程管理；网络接收在后台执行。
internal sealed class MessageSubscription(Dispatcher dispatcher, MessageStore store, LogService log) : IAsyncDisposable
{
    private readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(10) };
    private CancellationTokenSource? _session;
    private string? _serverUrl;
    private Task _worker = Task.CompletedTask;

    public void Connect(string serverUrl)
    {
        if (_serverUrl == serverUrl)
        {
            return;
        }

        var previousSession = _session;
        var previousWorker = _worker;
        previousSession?.Cancel();
        _serverUrl = serverUrl;
        _session = new CancellationTokenSource();
        var token = _session.Token;
        _worker = Task.Run(async () =>
        {
            try
            {
                await previousWorker;
            }
            finally
            {
                previousSession?.Dispose();
            }
            await ReceiveAsync(new Uri(serverUrl), token);
        });
    }

    private async Task ReceiveAsync(Uri server, CancellationToken token)
    {
        var reportedFailure = false;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await foreach (var messageEvent in EventStream.ReadAsync(_client, server, token))
                {
                    reportedFailure = false;
                    await dispatcher.InvokeAsync(() => store.Receive(messageEvent), DispatcherPriority.Normal, token);
                }
                ReportFailure("消息流已关闭");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                ReportFailure(ex.Message);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
        }

        void ReportFailure(string reason)
        {
            if (!reportedFailure && !token.IsCancellationRequested)
            {
                log.WriteSystem($"无法订阅 {server}：{reason}。将自动重连。");
                reportedFailure = true;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _session?.Cancel();
        try
        {
            await _worker;
        }
        finally
        {
            _session?.Dispose();
            _client.Dispose();
        }
    }
}
