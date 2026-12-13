# MessageBubble

Windows 桌面置顶半透明消息气泡工具（基于 C# / .NET 10 WPF + 内置轻量 HTTP API），附带独立桌面 API 测试工具 `MessageBubble.Tester` 与完整 RESTful 接口规范。

## 快速运行

```powershell
# 编译整个解决方案（含气泡主程序与测试工具）
dotnet build MessageBubble.slnx -c Release

# 启动气泡主程序
dotnet run --project MessageBubble\MessageBubble.csproj -c Release --no-build

# 启动独立测试工具（发送各类消息、场景包与远程 Dock 调试）
dotnet run --project MessageBubble.Tester\MessageBubble.Tester.csproj -c Release --no-build
```

## 核心功能

1. **悬浮置顶与拖动 / Dock 贴边停靠**
   - 无标题栏、无系统边框、半透明黑色圆角窗口，始终位于桌面最顶层（不占用任务栏和 `Alt+Tab`）。
   - **增强拖动**：顶部配备紧凑拖动把手栏（显示运行指示灯、停靠状态、Dock 菜单、自动隐藏开关与隐藏按钮），按住顶部把手或消息区任意位置均可自由拖动；支持四边/四角拖拽缩放。
   - **边缘吸附与自动隐藏（类 QQ 贴边）**：拖动靠近屏幕左/右/上/下边缘时高亮蓝色吸附指示线，松手自动贴边停靠；开启自动隐藏后移开鼠标自动收起为 8px 贴边提示条，鼠标悬停或收到新消息时自动平滑滑出（新消息展示 4 秒后收回），拖离边缘即可恢复自由浮窗；双击顶部栏可快速贴边/展开收起。
   - **单行跑马灯**：每条消息显示 `[HH:mm:ss]` 时间戳与级别徽章（`DBG` / `INF` / `OK` / `WRN` / `ERR` / `CRT`），超长文本自动平滑无缝跑马灯滚动，鼠标悬停暂停。
2. **消息上限、TTL 与持久化日志**
   - 界面默认保留最新 **10 条**消息，支持 `ttlSeconds` 临时过期消息与 `dedupeKey` 原地进度替换。
   - 所有接收到的消息均实时写入程序目录 `logs\messages-YYYY-MM-DD.log`。
3. **系统托盘菜单**
   - 左键或右键点击托盘蓝色气泡图标可打开菜单：**显示/隐藏窗口**、**停靠位置 (Dock)**（自由浮动/左/右/顶/底/自动隐藏/收起展开）、**清空屏幕**、**设置**、**日志**、**退出**。

## 配套服务器与接口标准

MessageBubble 内置 ASP.NET Core Kestrel HTTP 服务（默认监听 `http://127.0.0.1:18520`，支持可选 `apiKey` 鉴权与 `/api/v1/*` 版本路由）。

- 完整接口标准文档：[docs/API_SPEC.md](docs/API_SPEC.md)
- OpenAPI 3.0.3 规范文件：[docs/openapi.yaml](docs/openapi.yaml)（运行时亦可通过 `GET /api/openapi.json` 获取）

### 常用接口速览

| 方法与路径 | 说明 |
|---|---|
| `GET /api/health` | 健康检查、显示条数与当前 Dock 状态 |
| `GET /api/info` | 查询支持的 6 种消息级别、分类与上限 |
| `GET /api/openapi.json` | 实时 OpenAPI 3.0.3 JSON 文档 |
| `GET /api/messages` | 查询当前展示的消息（支持 `level`/`category`/`source`/`limit` 过滤） |
| `POST /api/messages` | 推送单条消息（支持 JSON / `text/plain` / Query 参数） |
| `POST /api/messages/batch` | 批量推送消息（单批最多 50 条） |
| `DELETE /api/messages` | 清空全部或按条件过滤清空屏幕消息 |
| `DELETE /api/messages/{id}` | 按消息 `id` 或 `dedupeKey` 删除单条 |
| `GET / POST /api/window/dock` | 查询或远程控制窗口停靠位置、展开收起与自动隐藏 |

### 快速推送示例

```powershell
$body = [System.Text.Encoding]::UTF8.GetBytes((@{
  level = "success"
  category = "build"
  source = "ci-runner"
  title = "Release 编译"
  message = "构建任务已完成，耗时 12.4 秒"
  tags = @("ci", "dotnet10")
} | ConvertTo-Json -Compress))

Invoke-RestMethod -Uri "http://127.0.0.1:18520/api/messages" `
  -Method Post -ContentType "application/json; charset=utf-8" -Body $body
```

## 独立测试工具 (`MessageBubble.Tester`)

运行 `MessageBubble.Tester` 可通过图形界面完成：
- **自定义发送**：选择 `debug / info / success / warn / error / critical` 六级级别、分类、来源、标题、标签、TTL、DedupeKey，并支持切换 `JSON` / `text/plain` / `Query` 格式。
- **多场景预设包**：一键测试六级全彩展示、超长跑马灯、5 秒 TTL 自动消失、同 Key 进度条原地刷新、运维告警流、CI/CD 流水线以及“延迟 3 秒唤醒贴边窗口”。
- **流式压测与 Dock 远程控制**：可配置间隔与条数连续压测，并直接调用 `/api/window/dock` 切换停靠方向与展开/收起状态，底部面板实时展示每次 HTTP 请求与响应详情及一键复制 `cURL`。
