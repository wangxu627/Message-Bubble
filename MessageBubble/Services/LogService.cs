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
        var meta = (item.Source, item.Category) switch
        {
            ({ Length: > 0 } s, { Length: > 0 } c) => $"[{s}/{c}] | ",
            ({ Length: > 0 } s, _) => $"[{s}] | ",
            (_, { Length: > 0 } c) => $"[{c}] | ",
            _ => string.Empty
        };

        var body = string.IsNullOrWhiteSpace(item.Title)
            ? item.Message
            : $"{item.Title}: {item.Message}";

        var line = $"{item.Timestamp:yyyy-MM-dd HH:mm:ss.fff} | [{item.Level.ToUpperInvariant()}] | {meta}[{item.SourceIp}] | {body}{Environment.NewLine}";
        lock (_lock)
        {
            Directory.CreateDirectory(_logDir);
            var filePath = GetCurrentLogFilePath(item.Timestamp);
            File.AppendAllText(filePath, line, new UTF8Encoding(false));
        }
    }

    public void WriteSystem(string text)
    {
        var now = DateTime.Now;
        var line = $"{now:yyyy-MM-dd HH:mm:ss.fff} | [SYSTEM] | [local] | {text}{Environment.NewLine}";
        lock (_lock)
        {
            Directory.CreateDirectory(_logDir);
            var filePath = GetCurrentLogFilePath(now);
            File.AppendAllText(filePath, line, new UTF8Encoding(false));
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
