# MessageBubble

MessageBubble 是一个 Windows 桌面置顶消息气泡工具。发送方通过 HTTP 把消息交给独立服务端，服务端再通过 SSE（Server-Sent Events）把消息广播给所有在线客户端。客户端不监听端口，可以分别设置不想显示的消息类型。

## 启动

从源码运行需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。服务端可在 Windows、Linux 或 macOS 上运行；桌面客户端需要 Windows。

**1. 启动服务端**（默认只监听 `http://127.0.0.1:18520`）：

```console
dotnet run --project MessageBubble.Server
```

如果发送方或客户端在其他机器上，用 `--urls` 指定服务端的局域网监听地址，例如：

```console
dotnet run --project MessageBubble.Server -- --urls http://192.168.1.20:18520
```

此服务不提供认证；能访问端口的设备都可以订阅、发送和清屏。仅允许受信网络访问，**不要直接暴露到公网**。跨信任边界时，请在服务前配置支持流式转发的 HTTPS 和访问控制，并限制入口流量。

**2. 在每台 Windows 电脑启动客户端**：

```console
dotnet run --project MessageBubble
```

客户端默认连接 `http://127.0.0.1:18520`。连接远程服务时，在托盘「设置」填写 `http://192.168.1.20:18520` 等服务端地址（不含 `/api/...`）。保存后客户端自动切换连接，断开后自动重连。同一台 Windows 用户会话仍只允许运行一个桌面客户端。

消息窗口仍支持拖动、缩放、透明度设置和长消息跑马灯；默认显示最新 10 条消息。收到的消息（包括被排除的消息）仍写入客户端的 `logs/messages-YYYY-MM-DD.log`。托盘「清空屏幕」只清当前客户端，不清日志。

### 按 `type` 过滤

在托盘「设置」的「排除消息类型」输入 `heartbeat, debug`，或退出客户端后在客户端程序同目录的 `config.json` 中加入以下字段（保留其他已有设置）：

```json
{
  "serverUrl": "http://192.168.1.20:18520",
  "excludedTypes": ["heartbeat", "debug"]
}
```

过滤按完整类型名匹配，忽略大小写和首尾空白。空列表显示全部；排除 `default` 可隐藏未指定类型的消息。修改设置只影响后续收到的消息。旧配置没有 `serverUrl` 时会把旧 `apiPort` 用作本机连接端口；原 `bindHost` 是监听配置，不再由客户端使用。自定义端口的用户还需用 `--urls` 为服务端指定该端口。

## 服务端 HTTP API

### `POST /api/messages`：广播消息

```bash
curl http://127.0.0.1:18520/api/messages \
  -H 'Content-Type: application/json' \
  -d '{"message":"构建已完成", "level":"success", "type":"build", "color":"#38BDF8"}'
```

| 字段 | 含义 |
| --- | --- |
| `message` | 必填，非空消息。保留 `text` / `content` 别名，换行和制表符在显示时合并为空格。 |
| `type` | 可选，供客户端过滤的分类。缺失、`null` 或空白时为 `default`。 |
| `color` | 可选，消息文字的十六进制颜色 `#RRGGBB`，合法时优先于 `level`。缺失或非法时按 `level` 着色。 |
| `level` | 可选，默认 `info`（白色）；`warn` 为黄色、`error` 为红色、`success` 为绿色。为兼容旧调用，缺少 `level` 时仍将 `type` 中已知的旧级别（如 `warning`、`success`）用作级别。 |

仍支持 UTF-8 / GBK 纯文本和空请求体的 `?message=...&level=...` 调用。例如 `curl -d '纯文本消息' http://127.0.0.1:18520/api/messages`。成功返回 `{"ok":true,"id":"…","timestamp":"…"}`，表示服务端接受请求，不表示每个客户端已显示。空消息或非法 JSON 返回 `400`，请求体超过 64 KiB 返回 `413`。

### `GET /api/events`：订阅实时事件

```bash
curl -N http://127.0.0.1:18520/api/events
```

响应为 UTF-8 `text/event-stream`；每条事件以 `data: <JSON>` 加空行结束。消息和清屏共用同一事件流，例如：

```text
data: {"action":"message","message":{"id":"…","timestamp":"2026-01-01T00:00:00Z","text":"构建已完成","level":"success","sourceIp":"127.0.0.1","color":"#38BDF8","type":"build"}}

data: {"action":"clear","message":null}
```

服务端在空闲时发送 SSE 注释作为心跳。事件只广播给当前在线订阅者，不持久化或补发；跟不上的客户端会被断开，避免阻塞其他订阅者。反向代理须关闭 SSE 响应缓冲并允许长连接。

### `DELETE /api/messages`：广播清屏

```bash
curl -X DELETE http://127.0.0.1:18520/api/messages
```

清空所有在线客户端的显示，不删除各自日志。

### `GET /api/health`：健康检查

```bash
curl http://127.0.0.1:18520/api/health
```

返回 `ok`、`listen` 和 `connectedClients`。旧版的 `displayedCount` 不再返回，因为每个客户端的过滤及显示状态不同。

## 开发验证

```console
dotnet test MessageBubble.Tests
```

这组测试通过真实 HTTP 和 SSE 连接覆盖多客户端并发广播、断连清理、清屏、旧请求格式、颜色及类型过滤规则。Windows 上还可以运行 `dotnet build MessageBubble.slnx` 编译桌面客户端，并用两个 Windows 会话分别设置过滤条件，检查同一条广播在两个窗口中的显示差异。
