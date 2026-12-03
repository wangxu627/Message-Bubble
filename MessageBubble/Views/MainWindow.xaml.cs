using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using MessageBubble.Models;
using MessageBubble.Services;

namespace MessageBubble.Views;

public partial class MainWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const double ScreenMargin = 16.0;

    private readonly ConfigService _configService;
    private readonly MessageStore _messageStore;
    private bool _isApplyingConfig;
    private bool _allowClose;

    public MainWindow(ConfigService configService, MessageStore messageStore)
    {
        InitializeComponent();

        _configService = configService;
        _messageStore = messageStore;

        MessagesItemsControl.ItemsSource = _messageStore.Messages;
        _messageStore.Messages.CollectionChanged += Messages_CollectionChanged;
        _configService.ConfigChanged += OnConfigChanged;

        ApplyConfig(_configService.Current, setPosition: true);
        UpdateEmptyState();

        SourceInitialized += MainWindow_SourceInitialized;
        SizeChanged += MainWindow_SizeChanged;
        LocationChanged += MainWindow_LocationChanged;
        Deactivated += (_, _) => Topmost = true;
    }

    public void AllowShutdown() => _allowClose = true;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        // Hide from Alt+Tab switcher while remaining a topmost desktop widget
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
        }
    }

    private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateEmptyState();
        Dispatcher.InvokeAsync(() =>
        {
            MessageScrollViewer.ScrollToBottom();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void UpdateEmptyState()
    {
        EmptyHintText.Visibility = _messageStore.Messages.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnConfigChanged(AppConfig cfg)
    {
        Dispatcher.Invoke(() => ApplyConfig(cfg, setPosition: false));
    }

    public void ApplyConfig(AppConfig cfg, bool setPosition)
    {
        _isApplyingConfig = true;
        try
        {
            Width = cfg.WindowWidth;
            Height = cfg.WindowHeight;
            BackgroundBrush.Opacity = Math.Clamp(cfg.Opacity, 0.10, 1.0);

            if (setPosition)
            {
                var workArea = SystemParameters.WorkArea;
                if (cfg.Left.HasValue && cfg.Top.HasValue && IsVisibleOnWorkArea(cfg.Left.Value, cfg.Top.Value, Width, Height, workArea))
                {
                    Left = cfg.Left.Value;
                    Top = cfg.Top.Value;
                }
                else
                {
                    PositionBottomRight();
                }
            }
        }
        finally
        {
            _isApplyingConfig = false;
        }
    }

    public void PositionBottomRight()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - ScreenMargin;
        Top = workArea.Bottom - Height - ScreenMargin;
    }

    private static bool IsVisibleOnWorkArea(double left, double top, double width, double height, Rect workArea)
    {
        var windowRect = new Rect(left, top, width, height);
        windowRect.Intersect(workArea);
        return !windowRect.IsEmpty && windowRect.Width >= 40 && windowRect.Height >= 30;
    }

    private void RootBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch
            {
                // Ignore if mouse was released mid-call
            }
        }
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isApplyingConfig || !IsLoaded)
        {
            return;
        }

        _configService.Update(cfg =>
        {
            cfg.WindowWidth = Math.Round(ActualWidth);
            cfg.WindowHeight = Math.Round(ActualHeight);
        }, raiseEvent: false);

        MessageScrollViewer.ScrollToBottom();
    }

    private void MainWindow_LocationChanged(object? sender, EventArgs e)
    {
        if (_isApplyingConfig || !IsLoaded || double.IsNaN(Left) || double.IsNaN(Top))
        {
            return;
        }

        _configService.Update(cfg =>
        {
            cfg.Left = Math.Round(Left);
            cfg.Top = Math.Round(Top);
        }, raiseEvent: false);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
