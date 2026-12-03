# MessageBubble

Windows 桌面右下角置顶半透明消息气泡工具（基于 C# / .NET 10 WPF + 内置轻量 HTTP API）。

## 已编译可执行文件

直接双击运行：
`publish\MessageBubble.exe`

*(也可以通过命令行运行源码：`dotnet run --project MessageBubble/MessageBubble.csproj`)*

## 功能说明

1. **悬浮置顶窗口**
   - 无标题栏、无系统边框、半透明黑色圆角窗口，始终位于桌面最顶层（不占用任务栏和 `Alt+Tab`）。
   - 首次启动自动贴靠在主屏幕右下角，支持**按住窗口任意区域拖动位置**、**鼠标移至窗口四边/四角拖拽缩放大小**，位置与尺寸自动保存到同目录 `config.json`。
   - **单行跑马灯**：每条消息占一行，前面带 `[HH:mm:ss]` 时间戳；超长显示不完时自动开启平滑无缝跑马灯循环滚动，鼠标悬停在该行上自动暂停滚动方便阅读。
2. **消息上限与持久化日志**
   - 界面最多保留最新 **10 条**消息（新消息追加在最底部，超过 10 条自动顶掉最早一条）。
   - 所有接收到的消息均实时写入 `logs\messages-YYYY-MM-DD.log`。
3. **系统托盘菜单**
   - 左键或右键点击任务栏右下角蓝色气泡图标可打开菜单：**显示/隐藏窗口**、**清空屏幕**、**设置**（宽高、背景不透明度实时预览、API 端口、重置到右下角）、**日志**（一键打开当日日志文件）、**退出**。

## RESTful API 调用示例

默认监听本机：`http://127.0.0.1:18520`

### 1. 推送消息 `POST /api/messages`

**JSON 格式（推荐）**
- `message`：消息内容（必填）
- `level`：级别颜色（可选：`info` 白色、`warn` 黄色、`error` 红色、`success` 绿色）

**PowerShell 调用：**
```powershell
Invoke-RestMethod -Uri "http://127.0.0.1:18520/api/messages" `
  -Method Post `
  -ContentType "application/json; charset=utf-8" `
  -Body '{"message": "构建任务已完成，耗时 12.4 秒", "level": "success"}'
```

**curl 调用（同时兼容 UTF-8 与 Windows CMD 默认 GBK 编码）：**
```bash
curl -X POST http://127.0.0.1:18520/api/messages \
  -H "Content-Type: application/json" \
  -d "{\"message\":\"服务器 CPU 使用率达到 92%，请注意检查\",\"level\":\"warn\"}"
```

**纯文本直接推送：**
```bash
curl -X POST http://127.0.0.1:18520/api/messages -d "这是一条纯文本通知"
```

### 2. 清空当前屏幕 `DELETE /api/messages`
```bash
curl -X DELETE http://127.0.0.1:18520/api/messages
```

### 3. 健康检查 `GET /api/health`
```bash
curl http://127.0.0.1:18520/api/health
```
