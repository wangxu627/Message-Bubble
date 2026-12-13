using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MessageBubble.Tester.Models;
using MessageBubble.Tester.Services;

namespace MessageBubble.Tester;

public partial class MainWindow : Window
{
    private static readonly Brush ConnectedBg = CreateFrozen(0xDC, 0xFC, 0xE7);
    private static readonly Brush ConnectedFg = CreateFrozen(0x15, 0x80, 0x3D);
    private static readonly Brush DisconnectedBg = CreateFrozen(0xFE, 0xE2, 0xE2);
    private static readonly Brush DisconnectedFg = CreateFrozen(0xB9, 0x1C, 0x1C);

    private static readonly string[] SampleLevels = ["debug", "info", "success", "warn", "error", "critical"];
    private static readonly string[] SampleCategories = ["general", "build", "monitor", "network", "security", "deploy", "chat", "task"];

    private readonly BubbleApiClient _client = new();
    private readonly ObservableCollection<ApiLogEntry> _logs = [];
    private CancellationTokenSource? _streamCts;
    private int _sampleCursor;

    public MainWindow()
    {
        InitializeComponent();
        LogListBox.ItemsSource = _logs;
        _client.RequestLogged += OnRequestLogged;

        Loaded += async (_, _) => await CheckHealthAsync();
        Closed += (_, _) =>
        {
            _streamCts?.Cancel();
            _streamCts?.Dispose();
            _client.Dispose();
        };
    }

    private void SyncClientConfig()
    {
        _client.BaseUrl = ServerUrlTextBox.Text.Trim();
        _client.ApiKey = ApiKeyTextBox.Text.Trim();
    }

    private void OnRequestLogged(ApiLogEntry entry)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _logs.Insert(0, entry);
            while (_logs.Count > 100)
            {
                _logs.RemoveAt(_logs.Count - 1);
            }

            LogListBox.SelectedIndex = 0;
        });
    }

    private async Task CheckHealthAsync()
    {
        SyncClientConfig();
        var entry = await _client.GetHealthAsync();

        if (entry.Success)
        {
            var dockInfo = string.Empty;
            try
            {
                using var doc = JsonDocument.Parse(entry.ResponseBody);
                var count = doc.RootElement.TryGetProperty("displayedCount", out var dc) ? dc.GetInt32() : 0;
                var edge = doc.RootElement.TryGetProperty("dockEdge", out var de) ? de.GetString() : "none";
                dockInfo = $" · {count}条 · {edge}";
            }
            catch
            {
                // Ignore parse error
            }

            StatusBadgeBorder.Background = ConnectedBg;
            ConnectionStatusText.Foreground = ConnectedFg;
            ConnectionStatusText.Text = $"已连接{dockInfo}";
        }
        else
        {
            StatusBadgeBorder.Background = DisconnectedBg;
            ConnectionStatusText.Foreground = DisconnectedFg;
            ConnectionStatusText.Text = entry.StatusCode > 0 ? $"HTTP {entry.StatusCode}" : "未连接";
        }
    }

    private async void CheckHealth_Click(object sender, RoutedEventArgs e) => await CheckHealthAsync();

    private async void GetInfo_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.GetInfoAsync();
    }

    private async void GetOpenApi_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.GetOpenApiAsync();
    }

    private async void ClearScreen_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.DeleteMessagesAsync();
    }

    private string GetSelectedLevel()
    {
        RadioButton[] radios =
        [
            LevelDebugRadio, LevelInfoRadio, LevelSuccessRadio,
            LevelWarnRadio, LevelErrorRadio, LevelCriticalRadio
        ];
        return radios.FirstOrDefault(r => r.IsChecked == true)?.Tag?.ToString() ?? "info";
    }

    private async void SendCustomMessage_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        var msg = MessageBodyTextBox.Text;
        var level = GetSelectedLevel();
        var category = string.IsNullOrWhiteSpace(CategoryComboBox.Text) ? null : CategoryComboBox.Text.Trim();
        var source = string.IsNullOrWhiteSpace(SourceTextBox.Text) ? null : SourceTextBox.Text.Trim();
        var title = string.IsNullOrWhiteSpace(TitleTextBox.Text) ? null : TitleTextBox.Text.Trim();
        var dedupeKey = string.IsNullOrWhiteSpace(DedupeKeyTextBox.Text) ? null : DedupeKeyTextBox.Text.Trim();

        int? ttlSeconds = null;
        if (int.TryParse(TtlTextBox.Text.Trim(), out var parsedTtl) && parsedTtl > 0)
        {
            ttlSeconds = parsedTtl;
        }

        var tags = TagsTextBox.Text
            .Split([',', '，', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 0)
            .ToArray();

        if (FormatPlainRadio.IsChecked == true)
        {
            await _client.SendMessagePlainTextAsync(msg, level, category, source, title);
        }
        else if (FormatQueryRadio.IsChecked == true)
        {
            await _client.SendMessageQueryAsync(msg, level, category, source, title, ttlSeconds, dedupeKey);
        }
        else
        {
            var payload = new
            {
                message = msg,
                level,
                title,
                category,
                source,
                tags = tags.Length > 0 ? tags : null,
                ttlSeconds,
                dedupeKey
            };
            await _client.SendMessageJsonAsync(payload);
        }
    }

    private void FillSampleMessage_Click(object sender, RoutedEventArgs e)
    {
        var idx = _sampleCursor++;
        var (level, category, source, title, msg) = (idx % 6) switch
        {
            0 => ("debug", "network", "api-gateway", "Trace 耗时", "GET /v2/orders/98412 upstream latency 42ms, cache HIT"),
            1 => ("info", "task", "scheduler", "定时任务开始", "夜间报表归档任务已启动，预计处理 12,480 条记录"),
            2 => ("success", "deploy", "argocd", "发布完成", "production-cn-east 集群滚动更新完成 (3/3 Pods Ready)"),
            3 => ("warn", "monitor", "node-04", "内存使用偏高", "JVM OldGen 使用率连续 3 分钟超过 85%，请留意 GC 波动"),
            4 => ("error", "build", "jenkins-ci", "单测失败", "PaymentServiceTests.Refund_Should_Rollback 断言失败 (ExitCode=1)"),
            _ => ("critical", "security", "waf-edge", "异常访问拦截", "检测到来自 203.0.113.45 的高频爆破请求，已自动封禁 15 分钟")
        };

        RadioButton[] radios = [LevelDebugRadio, LevelInfoRadio, LevelSuccessRadio, LevelWarnRadio, LevelErrorRadio, LevelCriticalRadio];
        foreach (var r in radios)
        {
            r.IsChecked = string.Equals(r.Tag?.ToString(), level, StringComparison.OrdinalIgnoreCase);
        }

        CategoryComboBox.Text = category;
        SourceTextBox.Text = source;
        TitleTextBox.Text = title;
        MessageBodyTextBox.Text = msg;
    }

    private void ClearCustomInputs_Click(object sender, RoutedEventArgs e)
    {
        TitleTextBox.Text = string.Empty;
        DedupeKeyTextBox.Text = string.Empty;
        TtlTextBox.Text = "0";
        MessageBodyTextBox.Text = string.Empty;
    }

    private async void ScenarioAllLevels_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        object[] items =
        [
            new { level = "debug", category = "network", source = "trace", title = "调试跟踪", message = "SQL query executed in 3.2ms (rows=18)" },
            new { level = "info", category = "general", source = "hub", title = "系统通知", message = "当前在线设备 14 台，消息通道连接正常" },
            new { level = "success", category = "build", source = "ci", title = "构建通过", message = "MessageBubble.slnx Release 编译成功 (0 errors)" },
            new { level = "warn", category = "monitor", source = "host-01", title = "CPU 阈值预警", message = "CPU 瞬时负载达到 88%，建议检查后台编译进程" },
            new { level = "error", category = "deploy", source = "docker", title = "容器重启", message = "worker-pdf exited with code 137 (OOMKilled)" },
            new { level = "critical", category = "security", source = "db-master", title = "主库故障告警", message = "主数据库响应超时 > 5000ms，已触发自动故障转移！" }
        ];
        await _client.SendBatchAsync(items);
    }

    private async void ScenarioLongMarquee_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.SendMessageJsonAsync(new
        {
            level = "info",
            category = "build",
            source = "release-bot",
            title = "长文本跑马灯验证",
            message = "这是一条专门用于测试单行无缝跑马灯滚动效果的超长混合消息：Pipeline #8921 deployed artifact v1.1.0-rc2 to cluster-ap-southeast-1 with zero downtime; 鼠标悬停在该行上方即可自动暂停滚动以便阅读完整详情。"
        });
    }

    private async void ScenarioTtl_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.SendMessageJsonAsync(new
        {
            level = "warn",
            category = "task",
            source = "ttl-demo",
            title = "5秒临时通知",
            message = "这条消息将在 5 秒后自动从桌面气泡中消失，但日志文件中会永久保留记录。",
            ttlSeconds = 5,
            tags = new[] { "ttl", "auto-expire" }
        });
    }

    private async void ScenarioDedupeProgress_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        var btn = (Button)sender;
        btn.IsEnabled = false;
        try
        {
            (int Pct, string Level, string Text)[] steps =
            [
                (20, "info", "正在连接备份仓库 (20%)..."),
                (45, "info", "正在打包增量快照 1.2 GB (45%)..."),
                (75, "info", "正在校验 SHA-256 分片 (75%)..."),
                (90, "warn", "网络轻微抖动，正在重传分片 #14 (90%)..."),
                (100, "success", "全量同步完成，耗时 4.1 秒 (100%)")
            ];

            foreach (var (pct, level, text) in steps)
            {
                await _client.SendMessageJsonAsync(new
                {
                    level,
                    category = "task",
                    source = "sync-agent",
                    title = "数据同步",
                    message = text,
                    dedupeKey = "sync-job-42"
                });
                if (pct < 100)
                {
                    await Task.Delay(700);
                }
            }
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    private async void ScenarioOpsAlerts_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        object[] items =
        [
            new { level = "warn", category = "monitor", source = "redis-01", title = "内存水位", message = "Redis 内存使用率达到 84% (6.7GB / 8GB)" },
            new { level = "error", category = "network", source = "nginx-lb", title = "502 异常增多", message = "上游 /api/checkout 过去 1 分钟返回 23 次 502 Bad Gateway" },
            new { level = "critical", category = "monitor", source = "pg-primary", title = "连接池打满", message = "PostgreSQL active connections 198/200，请立即扩容" },
            new { level = "success", category = "monitor", source = "watchdog", title = "自动扩容完成", message = "已新增 2 个只读副本，当前负载回落至 41%" }
        ];
        await _client.SendBatchAsync(items);
    }

    private async void ScenarioCiPipeline_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        var btn = (Button)sender;
        btn.IsEnabled = false;
        try
        {
            (string Level, string Title, string Msg)[] stages =
            [
                ("info", "Stage 1/4 Checkout", "拉取分支 main@a8f31c2 完成"),
                ("info", "Stage 2/4 Build", "dotnet build -c Release 编译中..."),
                ("success", "Stage 3/4 Test", "128/128 单元测试全部通过 (耗时 3.4s)"),
                ("success", "Stage 4/4 Publish", "制品 MessageBubble-v1.1.0.zip 已推送至发布目录")
            ];

            foreach (var (lvl, title, msg) in stages)
            {
                await _client.SendMessageJsonAsync(new
                {
                    level = lvl,
                    category = "build",
                    source = "ci-runner",
                    title,
                    message = msg
                });
                await Task.Delay(650);
            }
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    private async void ScenarioPlainMultiLine_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        var multiLine = "🚀 服务启动通知\n\t节点: win-desktop-01\r\n\t状态: Ready (多行换行与制表符将被自动折叠为整洁单行)";
        await _client.SendMessagePlainTextAsync(multiLine, level: "info", category: "chat", source: "plain-client");
    }

    private async void ScenarioDelayedDockPeek_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        var btn = (Button)sender;
        btn.IsEnabled = false;
        try
        {
            await _client.SetDockAsync(edge: "right", autoHide: true, expanded: false, visible: true);
            await Task.Delay(3000);
            await _client.SendMessageJsonAsync(new
            {
                level = "critical",
                category = "monitor",
                source = "dock-probe",
                title = "新消息唤醒",
                message = "窗口已从右侧贴边自动滑出展示此紧急通知，约 4 秒后若鼠标未悬停将自动收回。"
            });
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    private async void StartStream_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        _streamCts?.Cancel();
        _streamCts?.Dispose();
        _streamCts = new CancellationTokenSource();
        var ct = _streamCts.Token;

        var intervalMs = int.TryParse((StreamIntervalComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var iv) ? iv : 800;
        var totalCount = int.TryParse((StreamCountComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var cnt) ? cnt : 10;
        var includeLong = StreamIncludeLongCheckBox.IsChecked == true;
        var includeTtl = StreamIncludeTtlCheckBox.IsChecked == true;

        StartStreamButton.IsEnabled = false;
        StopStreamButton.IsEnabled = true;
        var sent = 0;

        try
        {
            while (!ct.IsCancellationRequested && (totalCount == 0 || sent < totalCount))
            {
                sent++;
                var lvl = SampleLevels[(sent - 1) % SampleLevels.Length];
                var cat = SampleCategories[(sent - 1) % SampleCategories.Length];
                var msg = includeLong && sent % 4 == 0
                    ? $"[流式压测 #{sent}] 这是一条超长压力测试消息，用于观察高频推送时跑马灯动画与 10 条滚动窗口队列淘汰是否顺滑无卡顿 (batch-seq={sent})。"
                    : $"[流式压测 #{sent}] 模拟实时事件流 · 级别={lvl} · 分类={cat} · 时间={DateTime.Now:HH:mm:ss.fff}";

                int? ttl = includeTtl && sent % 3 == 0 ? 6 : null;

                await _client.SendMessageJsonAsync(new
                {
                    level = lvl,
                    category = cat,
                    source = "load-gen",
                    title = $"Stream #{sent}",
                    message = msg,
                    ttlSeconds = ttl
                });

                StreamProgressText.Text = totalCount > 0 ? $"已发送: {sent} / {totalCount}" : $"已发送: {sent} (持续中)";
                await Task.Delay(intervalMs, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped by user
        }
        finally
        {
            StartStreamButton.IsEnabled = true;
            StopStreamButton.IsEnabled = false;
        }
    }

    private void StopStream_Click(object sender, RoutedEventArgs e)
    {
        _streamCts?.Cancel();
    }

    private async void DockEdgeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string edge })
        {
            SyncClientConfig();
            await _client.SetDockAsync(edge: edge, visible: true);
        }
    }

    private async void DockExpand_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.SetDockAsync(expanded: true, visible: true);
    }

    private async void DockCollapse_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.SetDockAsync(expanded: false);
    }

    private async void DockAutoHideOn_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.SetDockAsync(autoHide: true);
    }

    private async void DockAutoHideOff_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.SetDockAsync(autoHide: false);
    }

    private async void GetDockStatus_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.GetDockStatusAsync();
    }

    private async void GetMessages_Click(object sender, RoutedEventArgs e)
    {
        SyncClientConfig();
        await _client.GetMessagesAsync();
    }

    private void LogListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LogListBox.SelectedItem is not ApiLogEntry entry)
        {
            LogDetailTextBox.Text = string.Empty;
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"=== {entry.Method} {entry.FullUrl} ===");
        sb.AppendLine($"状态: {entry.StatusCode} | 耗时: {entry.ElapsedMs} ms");
        if (!string.IsNullOrWhiteSpace(entry.RequestHeadersPreview))
        {
            sb.AppendLine("--- Request Headers ---");
            sb.AppendLine(entry.RequestHeadersPreview);
        }
        if (!string.IsNullOrWhiteSpace(entry.RequestBody))
        {
            sb.AppendLine("--- Request Body ---");
            sb.AppendLine(entry.RequestBody);
        }
        sb.AppendLine("--- Response Body ---");
        sb.AppendLine(entry.ResponseBody);

        LogDetailTextBox.Text = sb.ToString();
    }

    private void CopyCurl_Click(object sender, RoutedEventArgs e)
    {
        if (LogListBox.SelectedItem is not ApiLogEntry entry)
        {
            return;
        }

        var sb = new StringBuilder($"curl -X {entry.Method} \"{entry.FullUrl}\"");
        if (!string.IsNullOrWhiteSpace(_client.ApiKey))
        {
            sb.Append($" -H \"X-API-Key: {_client.ApiKey}\"");
        }
        if (!string.IsNullOrWhiteSpace(entry.RequestBody))
        {
            var singleLine = entry.RequestBody.Replace("\r", "").Replace("\n", " ").Replace("\"", "\\\"");
            sb.Append(" -H \"Content-Type: application/json\"");
            sb.Append($" -d \"{singleLine}\"");
        }

        Clipboard.SetText(sb.ToString());
    }

    private void ClearLogs_Click(object sender, RoutedEventArgs e)
    {
        _logs.Clear();
        LogDetailTextBox.Text = string.Empty;
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
