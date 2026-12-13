# MessageBubble 接口标准规范 (API v1.1)

MessageBubble 内置基于 ASP.NET Core Kestrel 的轻量级 HTTP 服务（默认监听 `http://127.0.0.1:18520`，可在 `config.json` 中修改 `bindHost` 为 `0.0.0.0` 以开放局域网推送，并可配置 `apiKey` 启用鉴权）。

- **OpenAPI 规范文档**：[openapi.yaml](openapi.yaml)（运行时也可直接请求 `GET /api/openapi.json` 获取实时文档）
- **版本兼容**：所有 `/api/*` 路由同时支持 `/api/v1/*` 别名（如 `/api/v1/messages`）。
- **编码兼容**：支持 UTF-8 与 Windows CMD 默认 GBK（CP936）自动回退解码。

---

## 1. 鉴权规则（可选）

当 `config.json` 中的 `apiKey`（或在托盘【设置】中填写）非空时，除 `/api/health` 与 `/api/openapi.json` 外的接口均需携带以下任一请求头：

- `X-API-Key: <your-api-key>`
- `Authorization: Bearer <your-api-key>`

未通过校验返回 `401 Unauthorized`：

```json
{
  "ok": false,
  "errorCode": "UNAUTHORIZED",
  "error": "Missing or invalid API key."
}
```

---

## 2. 消息类型与字段标准

### 2.1 级别 (`level` / 别名 `type`, `severity`)

| `level` | 别名 | 徽章标签 | 颜色 | 语义说明 |
|---|---|---|---|---|
| `debug` | `dbg`, `trace` | `DBG` | 灰 `#9CA3AF` | 调试/跟踪日志 |
| `info` | *(默认)* | `INF` | 浅白 `#F3F4F6` | 普通状态通知 |
| `success` | `ok`, `pass` | `OK` | 绿 `#4ADE80` | 任务成功/构建通过 |
| `warn` | `warning` | `WRN` | 黄 `#FBBF24` | 警告阈值提醒 |
| `error` | `err`, `danger`, `fail` | `ERR` | 红 `#F87171` | 异常/失败通知 |
| `critical` | `fatal`, `alert`, `emergency` | `CRT` | 玫红加粗 `#FDA4AF` + 行底高亮 | 严重故障/紧急告警 |

### 2.2 请求字段模型 (`MessagePushRequest`)

| 字段 | 类型 | 必填 | 限制/说明 |
|---|---|---|---|
| `message` | `string` | 是 | 消息正文（别名 `text`、`content`），最长 4000 字符；换行/制表符自动折叠为单行 |
| `level` | `string` | 否 | 默认 `info`，见上表 6 级 |
| `title` | `string` | 否 | 可选标题，最长 120 字符；显示格式为 `[来源] 标题 - 正文` |
| `category` | `string` | 否 | 分类标识（建议 `general` / `build` / `monitor` / `network` / `security` / `deploy` / `chat` / `task`），最长 32 字符 |
| `source` | `string` | 否 | 来源应用/服务名（别名 `app`），最长 48 字符 |
| `tags` | `string[]` | 否 | 标签列表，最多 8 个，每个最长 24 字符 |
| `ttlSeconds` | `integer` | 否 | 屏幕自动过期秒数（别名 `ttl`，范围 `1 ~ 86400`，`0` 或省略表示常驻直到被新消息顶掉）；**日志文件仍永久保留** |
| `dedupeKey` | `string` | 否 | 原地更新键，最长 64 字符；若屏幕上已存在相同 `dedupeKey` 的消息则直接原地替换（适合进度更新） |

---

## 3. 接口列表

### 3.1 健康检查 `GET /api/health`
返回服务状态、展示数量、当前 Dock 停靠状态与运行时长。

```json
{
  "ok": true,
  "service": "MessageBubble",
  "version": "1.1.0",
  "apiVersion": "v1",
  "displayedCount": 3,
  "maxMessages": 10,
  "listen": "http://127.0.0.1:18520",
  "dockEdge": "right",
  "autoHide": true,
  "isCollapsed": false,
  "uptimeSeconds": 128.4,
  "timestamp": "2026-12-13T13:35:00.1234567+08:00"
}
```

### 3.2 服务能力描述 `GET /api/info`
返回支持的 `levels`、推荐 `categories`、长度/批量上限和 `openApiUrl`。

### 3.3 实时 OpenAPI 文档 `GET /api/openapi.json`
返回 OpenAPI 3.0.3 JSON 文档。

### 3.4 查询当前屏幕消息 `GET /api/messages`
支持可选查询参数：`?level=error&category=build&source=ci&limit=5`。

### 3.5 推送单条消息 `POST /api/messages`
支持三种方式：
1. `application/json`（推荐，支持全部扩展字段）
2. `text/plain`（纯文本，可叠加 `?level=&category=&source=&title=` 查询参数）
3. 空 Body + Query 参数（`POST /api/messages?message=hello&level=info`）

成功响应 (`200 OK`)：
```json
{
  "ok": true,
  "id": "20261213133500-001",
  "timestamp": "2026-12-13T13:35:00.1230000+08:00",
  "level": "success",
  "category": "build",
  "source": "ci-runner",
  "updated": false
}
```

### 3.6 批量推送 `POST /api/messages/batch`
支持顶层数组 `[ ... ]` 或 `{ "items": [ ... ] }`，单批 `1 ~ 50` 条。

### 3.7 按条件清空屏幕 `DELETE /api/messages`
不带参数清空全部屏幕消息；支持 `?level=&category=&source=` 按条件清理。返回 `{"ok": true, "removedCount": N}`。

### 3.8 删除单条消息 `DELETE /api/messages/{id}`
`{id}` 可传消息 `id` 或 `dedupeKey`。不存在时返回 `404` (`NOT_FOUND`)。

### 3.9 查询与控制窗口停靠 `GET /api/window/dock` · `POST /api/window/dock`
`POST` 请求体（所有字段均可选）：

```json
{
  "edge": "right",
  "autoHide": true,
  "expanded": true,
  "visible": true
}
```

- `edge`：`none` | `left` | `right` | `top` | `bottom`
- `autoHide`：是否启用停靠自动贴边隐藏
- `expanded`：`true` 立即滑出展开，`false` 立即贴边收起
- `visible`：`true` 显示窗口，`false` 隐藏到托盘

---

## 4. 错误码标准

| HTTP 状态 | `errorCode` | 说明 |
|---|---|---|
| `400` | `INVALID_JSON` | 请求体不是合法 JSON |
| `400` | `INVALID_PAYLOAD` | 缺少必填 `message` 或结构不符合要求 |
| `400` | `MESSAGE_TOO_LONG` | `message` 超过 4000 字符 |
| `400` | `INVALID_TTL` | `ttlSeconds` 非合法整数或超出 `1~86400` |
| `400` | `BATCH_SIZE_INVALID` | 批量条数不在 `1~50` 范围 |
| `400` | `INVALID_DOCK_EDGE` | `edge` 不是有效停靠枚举值 |
| `401` | `UNAUTHORIZED` | 启用 `apiKey` 后鉴权失败 |
| `404` | `NOT_FOUND` | 指定 `id` 或 `dedupeKey` 不存在 |

---

## 5. 调用示例

### PowerShell
```powershell
$body = [System.Text.Encoding]::UTF8.GetBytes((@{
  level = "critical"
  category = "monitor"
  source = "db-primary"
  title = "连接池耗尽"
  message = "主库连接池占用 100/100，请求排队超时"
  ttlSeconds = 30
  dedupeKey = "db-pool-alert"
} | ConvertTo-Json -Compress))

Invoke-RestMethod -Uri "http://127.0.0.1:18520/api/messages" `
  -Method Post -ContentType "application/json; charset=utf-8" -Body $body
```

### curl
```bash
curl -X POST http://127.0.0.1:18520/api/messages \
  -H "Content-Type: application/json" \
  -d '{"level":"success","category":"build","source":"github-actions","title":"Release v1.2","message":"编译与单测全部通过","tags":["ci","release"]}'
```

### Python
```python
import requests

requests.post(
    "http://127.0.0.1:18520/api/messages",
    json={
        "level": "warn",
        "category": "monitor",
        "source": "worker-01",
        "title": "磁盘预警",
        "message": "D 盘剩余空间不足 8%",
        "ttlSeconds": 60,
    },
    timeout=3,
)
```
