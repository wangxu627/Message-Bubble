using System.Threading;
using System.Windows;
using MessageBubble.Services;
using MessageBubble.Views;

namespace MessageBubble;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private ConfigService? _configService;
    private LogService? _logService;
    private MessageStore? _messageStore;
    private MessageSubscription? _subscription;
    private TrayIconService? _trayIconService;
    private MainWindow? _mainWindow;
    private SettingsWindow? _settingsWindow;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "Local\\MessageBubble_SingleInstance_Mutex", out var createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "MessageBubble 已经在运行中（请查看右下角系统托盘图标）。",
                "MessageBubble",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        _configService = new ConfigService();
        _logService = new LogService();
        _messageStore = new MessageStore(_logService, _configService);
        _subscription = new MessageSubscription(Dispatcher, _messageStore, _logService);

        _mainWindow = new MainWindow(_configService, _messageStore);
        MainWindow = _mainWindow;
        _mainWindow.Show();

        var cfg = _configService.Current;
        _trayIconService = new TrayIconService("MessageBubble 客户端")
        {
            IsWindowVisibleProvider = () => _mainWindow.IsVisible
        };

        _trayIconService.ToggleWindowRequested += ToggleMainWindow;
        _trayIconService.ClearScreenRequested += () => _messageStore.ClearDisplay();
        _trayIconService.OpenSettingsRequested += OpenSettingsWindow;
        _trayIconService.OpenLogsRequested += () => _logService.OpenCurrentLog();
        _trayIconService.ExitRequested += async () => await ExitApplicationAsync();

        _configService.ConfigChanged += updated => _subscription?.Connect(updated.ServerUrl!);
        _subscription.Connect(cfg.ServerUrl!);
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (_mainWindow.IsVisible)
        {
            _mainWindow.Hide();
        }
        else
        {
            _mainWindow.Show();
            _mainWindow.Topmost = true;
        }
    }

    private void OpenSettingsWindow()
    {
        if (_configService is null || _mainWindow is null)
        {
            return;
        }

        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_configService, _mainWindow);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private async Task ExitApplicationAsync()
    {
        if (_exiting)
        {
            return;
        }
        _exiting = true;

        // 先停订阅，再关闭窗口，避免退出时仍有事件排入 UI。
        var subscription = _subscription;
        _subscription = null;
        if (subscription is not null)
        {
            await subscription.DisposeAsync();
        }
        _settingsWindow?.Close();

        if (_mainWindow is not null)
        {
            _mainWindow.AllowShutdown();
            _mainWindow.Close();
        }

        _trayIconService?.Dispose();
        _trayIconService = null;

        _logService?.WriteSystem("Application exited cleanly.");

        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if not owned on current thread
            }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        Shutdown(0);
    }
}
