using System.IO;
using System.Text;
using System.Text.Json;
using MessageBubble.Models;

namespace MessageBubble.Services;

public sealed class ConfigService
{
    private readonly string _configPath;
    private readonly object _lock = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public AppConfig Current { get; private set; } = new();

    public event Action<AppConfig>? ConfigChanged;

    public ConfigService(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppContext.BaseDirectory;
        _configPath = Path.Combine(dir, "config.json");
        Load();
    }

    public void Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_configPath))
            {
                Current = Normalize(new AppConfig());
                SaveInternal(Current);
                return;
            }

            try
            {
                var json = File.ReadAllText(_configPath, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                Current = Normalize(loaded ?? new AppConfig());
            }
            catch
            {
                Current = Normalize(new AppConfig());
            }
        }
    }

    public void Update(Action<AppConfig> updater, bool raiseEvent = true)
    {
        AppConfig snapshot;
        lock (_lock)
        {
            var copy = Current.Clone();
            updater(copy);
            Current = Normalize(copy);
            SaveInternal(Current);
            snapshot = Current.Clone();
        }

        if (raiseEvent)
        {
            ConfigChanged?.Invoke(snapshot);
        }
    }

    private static AppConfig Normalize(AppConfig cfg)
    {
        cfg.WindowWidth = Math.Clamp(cfg.WindowWidth, 180, 1600);
        cfg.WindowHeight = Math.Clamp(cfg.WindowHeight, 80, 1200);
        cfg.Opacity = Math.Clamp(cfg.Opacity, 0.10, 1.0);
        cfg.ApiPort = cfg.ApiPort is >= 1024 and <= 65535 ? cfg.ApiPort : 18520;
        cfg.MaxMessages = cfg.MaxMessages > 0 ? cfg.MaxMessages : 10;
        cfg.BindHost = string.IsNullOrWhiteSpace(cfg.BindHost) ? "127.0.0.1" : cfg.BindHost.Trim();
        return cfg;
    }

    private void SaveInternal(AppConfig cfg)
    {
        try
        {
            var json = JsonSerializer.Serialize(cfg, JsonOptions);
            File.WriteAllText(_configPath, json, new UTF8Encoding(false));
        }
        catch
        {
            // Ignore transient IO failures
        }
    }
}
