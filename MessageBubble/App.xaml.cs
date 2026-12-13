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
    private ApiHostService? _apiHostService;
    private TrayIconService? _trayIconService;
    private MainWindow? _mainWindow;
    private SettingsWindow? _settingsWindow;

    protected override async void OnStartup(StartupEventArgs e)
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
        _messageStore = new MessageStore(Dispatcher, _logService, _configService);
        _apiHostService = new ApiHostService(_messageStore, _logService, _configService);

        _mainWindow = new MainWindow(_configService, _messageStore);
        MainWindow = _mainWindow;
        _apiHostService.DockControlHandler = _mainWindow.ApplyDockApiRequest;
        _mainWindow.Show();

        var cfg = _configService.Current;
        _trayIconService = new TrayIconService($"MessageBubble ({cfg.BindHost}:{cfg.ApiPort})")
        {
            IsWindowVisibleProvider = () => _mainWindow.IsVisible,
            DockStateProvider = () => (_mainWindow.CurrentDockEdge, _configService.Current.AutoHideWhenDocked, _mainWindow.IsCollapsed)
        };

        _trayIconService.ToggleWindowRequested += ToggleMainWindow;
        _trayIconService.ClearScreenRequested += () => _messageStore.ClearDisplay();
        _trayIconService.OpenSettingsRequested += OpenSettingsWindow;
        _trayIconService.OpenLogsRequested += () => _logService.OpenCurrentLog();
        _trayIconService.DockEdgeSelected += edge =>
        {
            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }
            _mainWindow.DockToEdge(edge, animate: true, persist: true);
        };
        _trayIconService.AutoHideToggled += enabled => _mainWindow.SetAutoHide(enabled);
        _trayIconService.ToggleCollapseRequested += () => _mainWindow.ToggleCollapse();
        _trayIconService.ExitRequested += async () => await ExitApplicationAsync();

        _configService.ConfigChanged += updated =>
        {
            _trayIconService?.UpdateTooltip($"MessageBubble ({updated.BindHost}:{updated.ApiPort})");
        };

        try
        {
            await _apiHostService.StartAsync(cfg.BindHost, cfg.ApiPort);
            _mainWindow.SetApiStatus(true);
        }
        catch (Exception ex)
        {
            _mainWindow.SetApiStatus(false);
            _logService.WriteSystem($"Failed to start API server on {cfg.BindHost}:{cfg.ApiPort} - {ex.Message}");
            _trayIconService.ShowNotification(
                "MessageBubble 端口冲突",
                $"无法监听 {cfg.BindHost}:{cfg.ApiPort}，请在托盘【设置】中更换端口。",
                System.Windows.Forms.ToolTipIcon.Warning);
        }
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
        if (_configService is null || _mainWindow is null || _apiHostService is null)
        {
            return;
        }

        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_configService, _mainWindow, _apiHostService);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private async Task ExitApplicationAsync()
    {
        _settingsWindow?.Close();

        if (_mainWindow is not null)
        {
            _mainWindow.AllowShutdown();
            _mainWindow.Close();
        }

        _trayIconService?.Dispose();
        _trayIconService = null;

        _messageStore?.CancelAllTtlTimers();

        if (_apiHostService is not null)
        {
            await _apiHostService.DisposeAsync();
            _apiHostService = null;
        }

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
