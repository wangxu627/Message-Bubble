using System.Diagnostics;
using System.IO;
using System.Text;
using MessageBubble.Models;

namespace MessageBubble.Services;

public sealed class LogService
{
    private readonly string _logDir;
    private readonly object _lock = new();

    public string LogDirectory => _logDir;

    public LogService(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppContext.BaseDirectory;
        _logDir = Path.Combine(dir, "logs");
        Directory.CreateDirectory(_logDir);
    }

    public string GetCurrentLogFilePath(DateTime? date = null)
    {
        var dt = date ?? DateTime.Now;
        return Path.Combine(_logDir, $"messages-{dt:yyyy-MM-dd}.log");
    }

    public void WriteMessage(MessageItem item)
    {
        var line = $"{item.Timestamp:yyyy-MM-dd HH:mm:ss.fff} | [{item.Level.ToUpperInvariant()}] | [{item.SourceIp}] | {item.Message}{Environment.NewLine}";
        AppendLine(item.Timestamp, line);
    }

    public void WriteSystem(string text)
    {
        var now = DateTime.Now;
        var line = $"{now:yyyy-MM-dd HH:mm:ss.fff} | [SYSTEM] | [local] | {text}{Environment.NewLine}";
        AppendLine(now, line);
    }

    private void AppendLine(DateTime timestamp, string line)
    {
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(_logDir);
                File.AppendAllText(GetCurrentLogFilePath(timestamp), line, new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 日志无法写入时仍继续接收和显示消息。
                Debug.WriteLine(ex.Message);
            }
        }
    }

    public void OpenCurrentLog()
    {
        Directory.CreateDirectory(_logDir);
        var currentFile = GetCurrentLogFilePath();
        if (!File.Exists(currentFile))
        {
            lock (_lock)
            {
                if (!File.Exists(currentFile))
                {
                    File.WriteAllText(currentFile, string.Empty, new UTF8Encoding(false));
                }
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = currentFile,
                UseShellExecute = true
            });
        }
        catch
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{ _logDir }\"",
                UseShellExecute = true
            });
        }
    }
}
