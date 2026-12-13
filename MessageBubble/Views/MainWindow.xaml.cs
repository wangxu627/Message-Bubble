using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MessageBubble.Models;
using MessageBubble.Services;

namespace MessageBubble.Views;

public partial class MainWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const double ScreenMargin = 16.0;

    private static readonly System.Windows.Media.Brush ActivePinBrush = CreateFrozenBrush(0xFF, 0x60, 0xA5, 0xFA);
    private static readonly System.Windows.Media.Brush MutedPinBrush = CreateFrozenBrush(0xB8, 0xE5, 0xE7, 0xEB);
    private static readonly System.Windows.Media.Brush ApiRunningBrush = CreateFrozenBrush(0xFF, 0x22, 0xC5, 0x5E);
    private static readonly System.Windows.Media.Brush ApiStoppedBrush = CreateFrozenBrush(0xFF, 0xF5, 0x9E, 0x0B);

    private readonly ConfigService _configService;
    private readonly MessageStore _messageStore;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _newMessagePeekTimer;
    private readonly DispatcherTimer _saveBoundsDebounceTimer;

    private DockEdge _dockEdge = DockEdge.None;
    private bool _isApplyingConfig;
    private bool _isDragging;
    private bool _isAnimating;
    private bool _isCollapsed;
    private bool _isContextMenuOpen;
    private bool _allowClose;
    private int _animGeneration;
    private double _expandedLeft;
    private double _expandedTop;

    public DockEdge CurrentDockEdge => _dockEdge;
    public bool IsCollapsed => _isCollapsed;

    public event Action<DockEdge, bool, bool>? DockStateChanged;

    public MainWindow(ConfigService configService, MessageStore messageStore)
    {
        InitializeComponent();

        _configService = configService;
        _messageStore = messageStore;

        _autoHideTimer = new DispatcherTimer();
        _autoHideTimer.Tick += AutoHideTimer_Tick;

        _newMessagePeekTimer = new DispatcherTimer();
        _newMessagePeekTimer.Tick += NewMessagePeekTimer_Tick;

        _saveBoundsDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _saveBoundsDebounceTimer.Tick += SaveBoundsDebounceTimer_Tick;

        MessagesItemsControl.ItemsSource = _messageStore.Messages;
        _messageStore.Messages.CollectionChanged += Messages_CollectionChanged;
        _configService.ConfigChanged += OnConfigChanged;

        ApplyConfig(_configService.Current, setPosition: true);
        UpdateEmptyState();
        UpdateHeaderUi();

        SourceInitialized += MainWindow_SourceInitialized;
        SizeChanged += MainWindow_SizeChanged;
        LocationChanged += MainWindow_LocationChanged;
        Deactivated += (_, _) => Topmost = true;
    }

    public void AllowShutdown() => _allowClose = true;

    public void SetApiStatus(bool running)
    {
        Dispatcher.InvokeAsync(() =>
        {
            StatusDot.Fill = running ? ApiRunningBrush : ApiStoppedBrush;
            StatusDot.ToolTip = running ? "HTTP API 服务运行中" : "HTTP API 服务未启动";
        });
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _autoHideTimer.Stop();
        _newMessagePeekTimer.Stop();
        _saveBoundsDebounceTimer.Stop();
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

        // Re-apply dock alignment once HWND exists so multi-monitor DPI work area is exact
        if (_dockEdge != DockEdge.None)
        {
            DockToEdge(_dockEdge, animate: false, persist: false);
            if (_configService.Current.AutoHideWhenDocked)
            {
                ScheduleAutoHide(TimeSpan.FromMilliseconds(1500));
            }
        }
    }

    private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateEmptyState();
        Dispatcher.InvokeAsync(() =>
        {
            MessageScrollViewer.ScrollToBottom();
        }, DispatcherPriority.Loaded);

        if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Replace)
        {
            if (_dockEdge != DockEdge.None && _configService.Current.AutoHideWhenDocked && IsVisible)
            {
                if (_isCollapsed)
                {
                    ExpandFromDock(animate: true);
                }
                ScheduleNewMessagePeek();
            }
        }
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
                if (cfg.Left.HasValue && cfg.Top.HasValue && ScreenHelper.IsVisibleOnAnyScreen(this, cfg.Left.Value, cfg.Top.Value, Width, Height))
                {
                    Left = cfg.Left.Value;
                    Top = cfg.Top.Value;
                }
                else
                {
                    PositionBottomRightCore();
                }

                if (cfg.DockEdge != DockEdge.None)
                {
                    DockToEdge(cfg.DockEdge, animate: false, persist: false);
                    if (cfg.AutoHideWhenDocked)
                    {
                        ScheduleAutoHide(TimeSpan.FromMilliseconds(1500));
                    }
                }
                else
                {
                    _dockEdge = DockEdge.None;
                    _isCollapsed = false;
                    UpdateCornerAndPeekVisuals();
                }
            }
            else if (_dockEdge != DockEdge.None)
            {
                if (!cfg.AutoHideWhenDocked && _isCollapsed)
                {
                    ExpandFromDock(animate: true);
                }
                else if (!_isCollapsed)
                {
                    DockToEdge(_dockEdge, animate: false, persist: false);
                }
            }

            UpdateHeaderUi();
        }
        finally
        {
            _isApplyingConfig = false;
        }
    }

    public void PositionBottomRight()
    {
        StopPositionAnimation();
        _autoHideTimer.Stop();
        _newMessagePeekTimer.Stop();
        _dockEdge = DockEdge.None;
        _isCollapsed = false;
        ResizeMode = ResizeMode.CanResize;
        ContentGrid.Opacity = 1.0;

        PositionBottomRightCore();
        UpdateCornerAndPeekVisuals();
        UpdateHeaderUi();

        _configService.Update(cfg =>
        {
            cfg.DockEdge = DockEdge.None;
            cfg.Left = Math.Round(Left);
            cfg.Top = Math.Round(Top);
        }, raiseEvent: false);

        NotifyDockStateChanged();
    }

    private void PositionBottomRightCore()
    {
        var workArea = ScreenHelper.GetWorkAreaDip(this);
        Left = workArea.Right - Width - ScreenMargin;
        Top = workArea.Bottom - Height - ScreenMargin;
        _expandedLeft = Left;
        _expandedTop = Top;
    }

    public void DockToEdge(DockEdge edge, bool animate = true, bool persist = true)
    {
        if (edge == DockEdge.None)
        {
            Undock(clampToWorkArea: false, persist: persist);
            return;
        }

        _autoHideTimer.Stop();
        _newMessagePeekTimer.Stop();
        StopPositionAnimation();

        var workArea = GetActiveWorkArea();
        var (targetLeft, targetTop) = ComputeDockedCoordinates(edge, workArea);

        _dockEdge = edge;
        _isCollapsed = false;
        _expandedLeft = targetLeft;
        _expandedTop = targetTop;

        ResizeMode = ResizeMode.CanResize;
        ContentGrid.Opacity = 1.0;
        UpdateCornerAndPeekVisuals();
        UpdateHeaderUi();

        if (animate)
        {
            AnimatePosition(targetLeft, targetTop, 180);
        }
        else
        {
            _isAnimating = true;
            try
            {
                Left = targetLeft;
                Top = targetTop;
            }
            finally
            {
                _isAnimating = false;
            }
        }

        if (persist)
        {
            _configService.Update(cfg =>
            {
                cfg.DockEdge = edge;
                cfg.Left = Math.Round(targetLeft);
                cfg.Top = Math.Round(targetTop);
            }, raiseEvent: false);
        }

        NotifyDockStateChanged();

        if (_configService.Current.AutoHideWhenDocked && !_isDragging && !_isContextMenuOpen && !ScreenHelper.IsCursorInsideWindow(this))
        {
            ScheduleAutoHide(TimeSpan.FromMilliseconds(_configService.Current.AutoHideDelayMs));
        }
    }

    public void Undock(bool clampToWorkArea = false, bool persist = true)
    {
        _autoHideTimer.Stop();
        _newMessagePeekTimer.Stop();
        StopPositionAnimation();

        if (_isCollapsed && _dockEdge != DockEdge.None)
        {
            var workArea = GetActiveWorkArea();
            var (expLeft, expTop) = ComputeDockedCoordinates(_dockEdge, workArea);
            Left = expLeft;
            Top = expTop;
        }

        _dockEdge = DockEdge.None;
        _isCollapsed = false;
        ResizeMode = ResizeMode.CanResize;
        ContentGrid.Opacity = 1.0;

        if (clampToWorkArea)
        {
            var workArea = GetActiveWorkArea();
            var w = EffectiveWidth;
            var h = EffectiveHeight;
            Left = Math.Clamp(Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - w));
            Top = Math.Clamp(Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - h));
        }

        _expandedLeft = Left;
        _expandedTop = Top;
        UpdateCornerAndPeekVisuals();
        UpdateHeaderUi();

        if (persist)
        {
            _configService.Update(cfg =>
            {
                cfg.DockEdge = DockEdge.None;
                cfg.Left = Math.Round(Left);
                cfg.Top = Math.Round(Top);
            }, raiseEvent: false);
        }

        NotifyDockStateChanged();
    }

    public void CollapseToDock(bool animate = true)
    {
        if (_dockEdge == DockEdge.None || !IsVisible || _isDragging || _isContextMenuOpen)
        {
            return;
        }

        _autoHideTimer.Stop();
        _newMessagePeekTimer.Stop();

        var workArea = GetActiveWorkArea();
        var (expLeft, expTop) = ComputeDockedCoordinates(_dockEdge, workArea);
        _expandedLeft = expLeft;
        _expandedTop = expTop;

        var peek = Math.Clamp(_configService.Current.PeekStripThickness, 4, 24);
        var w = EffectiveWidth;
        var h = EffectiveHeight;

        var (targetLeft, targetTop) = _dockEdge switch
        {
            DockEdge.Left => (workArea.Left - w + peek, expTop),
            DockEdge.Right => (workArea.Right - peek, expTop),
            DockEdge.Top => (expLeft, workArea.Top - h + peek),
            DockEdge.Bottom => (expLeft, workArea.Bottom - peek),
            _ => (expLeft, expTop)
        };

        _isCollapsed = true;
        ResizeMode = ResizeMode.NoResize;
        ContentGrid.Opacity = 0.0;
        UpdateCornerAndPeekVisuals();
        UpdateHeaderUi();

        if (animate)
        {
            AnimatePosition(targetLeft, targetTop, 200);
        }
        else
        {
            StopPositionAnimation();
            _isAnimating = true;
            try
            {
                Left = targetLeft;
                Top = targetTop;
            }
            finally
            {
                _isAnimating = false;
            }
        }

        NotifyDockStateChanged();
    }

    public void ExpandFromDock(bool animate = true)
    {
        if (_dockEdge == DockEdge.None)
        {
            return;
        }

        _autoHideTimer.Stop();

        var workArea = GetActiveWorkArea();
        var (targetLeft, targetTop) = ComputeDockedCoordinates(_dockEdge, workArea);
        _expandedLeft = targetLeft;
        _expandedTop = targetTop;

        _isCollapsed = false;
        ResizeMode = ResizeMode.CanResize;
        ContentGrid.Opacity = 1.0;
        UpdateCornerAndPeekVisuals();
        UpdateHeaderUi();

        if (animate)
        {
            AnimatePosition(targetLeft, targetTop, 180);
        }
        else
        {
            StopPositionAnimation();
            _isAnimating = true;
            try
            {
                Left = targetLeft;
                Top = targetTop;
            }
            finally
            {
                _isAnimating = false;
            }
        }

        NotifyDockStateChanged();
    }

    public void ToggleCollapse()
    {
        if (_dockEdge == DockEdge.None)
        {
            return;
        }

        if (_isCollapsed)
        {
            ExpandFromDock(animate: true);
        }
        else
        {
            CollapseToDock(animate: true);
        }
    }

    public void SetAutoHide(bool enabled)
    {
        _configService.Update(cfg => cfg.AutoHideWhenDocked = enabled, raiseEvent: true);

        if (_dockEdge != DockEdge.None)
        {
            if (enabled)
            {
                if (!ScreenHelper.IsCursorInsideWindow(this) && !_isContextMenuOpen)
                {
                    ScheduleAutoHide(TimeSpan.FromMilliseconds(_configService.Current.AutoHideDelayMs));
                }
            }
            else
            {
                _autoHideTimer.Stop();
                _newMessagePeekTimer.Stop();
                if (_isCollapsed)
                {
                    ExpandFromDock(animate: true);
                }
            }
        }

        UpdateHeaderUi();
        NotifyDockStateChanged();
    }

    public WindowDockStatus GetDockStatus() => new(
        DockEdge: _dockEdge.ToString().ToLowerInvariant(),
        AutoHide: _configService.Current.AutoHideWhenDocked,
        IsCollapsed: _isCollapsed,
        IsVisible: IsVisible,
        Left: Math.Round(Left, 1),
        Top: Math.Round(Top, 1),
        Width: Math.Round(EffectiveWidth, 1),
        Height: Math.Round(EffectiveHeight, 1));

    public WindowDockStatus ApplyDockApiRequest(WindowDockRequest? request)
    {
        return Dispatcher.Invoke(() =>
        {
            if (request is null)
            {
                return GetDockStatus();
            }

            if (request.Visible.HasValue)
            {
                if (request.Visible.Value)
                {
                    Show();
                    Topmost = true;
                }
                else
                {
                    Hide();
                }
            }

            if (request.AutoHide.HasValue)
            {
                _configService.Update(cfg => cfg.AutoHideWhenDocked = request.AutoHide.Value, raiseEvent: true);
            }

            if (!string.IsNullOrWhiteSpace(request.Edge)
                && Enum.TryParse<DockEdge>(request.Edge.Trim(), ignoreCase: true, out var targetEdge))
            {
                if (targetEdge == DockEdge.None)
                {
                    Undock(clampToWorkArea: true, persist: true);
                }
                else
                {
                    DockToEdge(targetEdge, animate: true, persist: true);
                }
            }

            if (request.Expanded.HasValue && _dockEdge != DockEdge.None)
            {
                if (request.Expanded.Value)
                {
                    ExpandFromDock(animate: true);
                }
                else
                {
                    _autoHideTimer.Stop();
                    _newMessagePeekTimer.Stop();
                    CollapseToDock(animate: true);
                }
            }
            else if (request.AutoHide.HasValue && !request.AutoHide.Value && _isCollapsed)
            {
                ExpandFromDock(animate: true);
            }

            UpdateHeaderUi();
            NotifyDockStateChanged();
            return GetDockStatus();
        });
    }

    private double EffectiveWidth => ActualWidth > 0 ? ActualWidth : Width;
    private double EffectiveHeight => ActualHeight > 0 ? ActualHeight : Height;

    private Rect GetActiveWorkArea()
    {
        if (!double.IsNaN(Left) && !double.IsNaN(Top))
        {
            var centerX = Left + EffectiveWidth / 2.0;
            var centerY = Top + EffectiveHeight / 2.0;
            return ScreenHelper.GetWorkAreaForPointDip(this, centerX, centerY);
        }
        return ScreenHelper.GetWorkAreaDip(this);
    }

    private (double Left, double Top) ComputeDockedCoordinates(DockEdge edge, Rect workArea)
    {
        var w = EffectiveWidth;
        var h = EffectiveHeight;
        var maxLeft = Math.Max(workArea.Left, workArea.Right - w);
        var maxTop = Math.Max(workArea.Top, workArea.Bottom - h);

        var clampedLeft = Math.Clamp(double.IsNaN(Left) ? workArea.Right - w - ScreenMargin : Left, workArea.Left, maxLeft);
        var clampedTop = Math.Clamp(double.IsNaN(Top) ? workArea.Bottom - h - ScreenMargin : Top, workArea.Top, maxTop);

        return edge switch
        {
            DockEdge.Left => (workArea.Left, clampedTop),
            DockEdge.Right => (workArea.Right - w, clampedTop),
            DockEdge.Top => (clampedLeft, workArea.Top),
            DockEdge.Bottom => (clampedLeft, workArea.Bottom - h),
            _ => (clampedLeft, clampedTop)
        };
    }

    private DockEdge DetectSnapEdge(Rect workArea)
    {
        var threshold = _configService.Current.SnapThreshold;
        var w = EffectiveWidth;
        var h = EffectiveHeight;

        var distLeft = Left - workArea.Left;
        var distRight = workArea.Right - (Left + w);
        var distTop = Top - workArea.Top;
        var distBottom = workArea.Bottom - (Top + h);

        var bestEdge = DockEdge.None;
        var bestScore = double.MaxValue;

        void Consider(DockEdge edge, double dist)
        {
            if (dist <= threshold)
            {
                var score = Math.Abs(dist);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestEdge = edge;
                }
            }
        }

        // Prefer Left/Right over Top/Bottom on exact tie
        Consider(DockEdge.Left, distLeft);
        Consider(DockEdge.Right, distRight);
        Consider(DockEdge.Top, distTop);
        Consider(DockEdge.Bottom, distBottom);

        return bestEdge;
    }

    private DockEdge FindNearestEdge(Rect workArea)
    {
        var w = EffectiveWidth;
        var h = EffectiveHeight;
        var candidates = new (DockEdge Edge, double Dist)[]
        {
            (DockEdge.Left, Math.Abs(Left - workArea.Left)),
            (DockEdge.Right, Math.Abs(workArea.Right - (Left + w))),
            (DockEdge.Top, Math.Abs(Top - workArea.Top)),
            (DockEdge.Bottom, Math.Abs(workArea.Bottom - (Top + h)))
        };

        return candidates.OrderBy(c => c.Dist).First().Edge;
    }

    private void AnimatePosition(double targetLeft, double targetTop, int durationMs)
    {
        var gen = ++_animGeneration;
        StopPositionAnimation(incrementGeneration: false);

        var currentLeft = Left;
        var currentTop = Top;
        if (Math.Abs(currentLeft - targetLeft) < 0.5 && Math.Abs(currentTop - targetTop) < 0.5)
        {
            _isAnimating = true;
            try
            {
                Left = targetLeft;
                Top = targetTop;
            }
            finally
            {
                _isAnimating = false;
            }
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(durationMs);

        var animLeft = new DoubleAnimation(currentLeft, targetLeft, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        };

        var animTop = new DoubleAnimation(currentTop, targetTop, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        };

        animLeft.Completed += (_, _) =>
        {
            if (gen != _animGeneration)
            {
                return;
            }

            _isAnimating = true;
            try
            {
                // Set base coordinates before releasing animation clocks to avoid a 1-frame jump
                Left = targetLeft;
                Top = targetTop;
                BeginAnimation(LeftProperty, null);
                BeginAnimation(TopProperty, null);
            }
            finally
            {
                _isAnimating = false;
            }
        };

        _isAnimating = true;
        try
        {
            BeginAnimation(LeftProperty, animLeft);
            BeginAnimation(TopProperty, animTop);
        }
        finally
        {
            _isAnimating = false;
        }
    }

    private void StopPositionAnimation(bool incrementGeneration = true)
    {
        if (incrementGeneration)
        {
            _animGeneration++;
        }

        _isAnimating = true;
        try
        {
            var curLeft = Left;
            var curTop = Top;
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            Left = curLeft;
            Top = curTop;
        }
        finally
        {
            _isAnimating = false;
        }
    }

    private void UpdateCornerAndPeekVisuals()
    {
        RootBorder.CornerRadius = _dockEdge switch
        {
            DockEdge.Left => new CornerRadius(0, 8, 8, 0),
            DockEdge.Right => new CornerRadius(8, 0, 0, 8),
            DockEdge.Top => new CornerRadius(0, 0, 8, 8),
            DockEdge.Bottom => new CornerRadius(8, 8, 0, 0),
            _ => new CornerRadius(8)
        };
        SnapPreviewBorder.CornerRadius = RootBorder.CornerRadius;

        if (!_isCollapsed || _dockEdge == DockEdge.None)
        {
            PeekStrip.Visibility = Visibility.Collapsed;
            return;
        }

        PeekStrip.Visibility = Visibility.Visible;
        switch (_dockEdge)
        {
            case DockEdge.Left:
                PeekStrip.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
                PeekStrip.VerticalAlignment = VerticalAlignment.Center;
                PeekStrip.Width = 4;
                PeekStrip.Height = Math.Clamp(EffectiveHeight * 0.35, 28, 72);
                PeekStrip.Margin = new Thickness(0, 0, 2, 0);
                break;
            case DockEdge.Right:
                PeekStrip.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                PeekStrip.VerticalAlignment = VerticalAlignment.Center;
                PeekStrip.Width = 4;
                PeekStrip.Height = Math.Clamp(EffectiveHeight * 0.35, 28, 72);
                PeekStrip.Margin = new Thickness(2, 0, 0, 0);
                break;
            case DockEdge.Top:
                PeekStrip.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                PeekStrip.VerticalAlignment = VerticalAlignment.Bottom;
                PeekStrip.Width = Math.Clamp(EffectiveWidth * 0.35, 36, 96);
                PeekStrip.Height = 4;
                PeekStrip.Margin = new Thickness(0, 0, 0, 2);
                break;
            case DockEdge.Bottom:
                PeekStrip.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                PeekStrip.VerticalAlignment = VerticalAlignment.Top;
                PeekStrip.Width = Math.Clamp(EffectiveWidth * 0.35, 36, 96);
                PeekStrip.Height = 4;
                PeekStrip.Margin = new Thickness(0, 2, 0, 0);
                break;
        }
    }

    private void UpdateHeaderUi()
    {
        DockStatusText.Text = _dockEdge switch
        {
            DockEdge.Left => "停靠 · 左",
            DockEdge.Right => "停靠 · 右",
            DockEdge.Top => "停靠 · 顶",
            DockEdge.Bottom => "停靠 · 底",
            _ => "MessageBubble"
        };

        var autoHide = _configService.Current.AutoHideWhenDocked;
        AutoHideToggleButton.Foreground = (_dockEdge != DockEdge.None && autoHide)
            ? ActivePinBrush
            : MutedPinBrush;
        AutoHideToggleButton.ToolTip = autoHide
            ? "自动隐藏：已开启（点击切换）"
            : "自动隐藏：已关闭（点击切换）";
    }

    private void UpdateSnapPreview(DockEdge previewEdge)
    {
        SnapPreviewBorder.BorderThickness = previewEdge switch
        {
            DockEdge.Left => new Thickness(3, 0, 0, 0),
            DockEdge.Right => new Thickness(0, 0, 3, 0),
            DockEdge.Top => new Thickness(0, 3, 0, 0),
            DockEdge.Bottom => new Thickness(0, 0, 0, 3),
            _ => new Thickness(0)
        };
    }

    private void ClearSnapPreview() => SnapPreviewBorder.BorderThickness = new Thickness(0);

    private void ScheduleAutoHide(TimeSpan delay)
    {
        _autoHideTimer.Stop();
        _autoHideTimer.Interval = delay;
        _autoHideTimer.Start();
    }

    private void ScheduleNewMessagePeek()
    {
        _autoHideTimer.Stop();
        _newMessagePeekTimer.Stop();
        _newMessagePeekTimer.Interval = TimeSpan.FromMilliseconds(_configService.Current.NewMessagePeekMs);
        _newMessagePeekTimer.Start();
    }

    private void AutoHideTimer_Tick(object? sender, EventArgs e)
    {
        _autoHideTimer.Stop();
        if (_dockEdge == DockEdge.None
            || !_configService.Current.AutoHideWhenDocked
            || _isCollapsed
            || _isDragging
            || _isContextMenuOpen)
        {
            return;
        }

        if (!ScreenHelper.IsCursorInsideWindow(this))
        {
            CollapseToDock(animate: true);
        }
        else if (!RootBorder.IsMouseOver)
        {
            // Mouse already left RootBorder but is still on the window edge/resize area;
            // re-check shortly so it still collapses once the cursor leaves the window.
            ScheduleAutoHide(TimeSpan.FromMilliseconds(200));
        }
    }

    private void NewMessagePeekTimer_Tick(object? sender, EventArgs e)
    {
        _newMessagePeekTimer.Stop();
        if (_dockEdge != DockEdge.None
            && _configService.Current.AutoHideWhenDocked
            && !_isDragging
            && !_isContextMenuOpen
            && !ScreenHelper.IsCursorInsideWindow(this))
        {
            CollapseToDock(animate: true);
        }
    }

    private void RootBorder_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HeaderButtonsPanel.Opacity = 1.0;
        _autoHideTimer.Stop();
        _newMessagePeekTimer.Stop();

        if (_dockEdge != DockEdge.None && _isCollapsed)
        {
            ExpandFromDock(animate: true);
        }
    }

    private void RootBorder_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HeaderButtonsPanel.Opacity = 0.65;

        if (_dockEdge != DockEdge.None
            && _configService.Current.AutoHideWhenDocked
            && !_isDragging
            && !_isContextMenuOpen)
        {
            ScheduleAutoHide(TimeSpan.FromMilliseconds(_configService.Current.AutoHideDelayMs));
        }
    }

    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            e.Handled = true;
            if (_dockEdge != DockEdge.None)
            {
                ToggleCollapse();
            }
            else
            {
                var workArea = GetActiveWorkArea();
                DockToEdge(FindNearestEdge(workArea), animate: true, persist: true);
            }
            return;
        }

        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        e.Handled = true;
        _autoHideTimer.Stop();
        _newMessagePeekTimer.Stop();
        StopPositionAnimation();

        if (_isCollapsed)
        {
            ExpandFromDock(animate: false);
        }

        _isDragging = true;
        try
        {
            DragMove();
        }
        catch
        {
            // Ignore if mouse button was released mid-call
        }
        finally
        {
            _isDragging = false;
            ClearSnapPreview();
        }

        HandleDragCompleted();
    }

    private void HandleDragCompleted()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top))
        {
            return;
        }

        var workArea = GetActiveWorkArea();
        if (_configService.Current.SnapToEdges)
        {
            var detectedEdge = DetectSnapEdge(workArea);
            if (detectedEdge != DockEdge.None)
            {
                DockToEdge(detectedEdge, animate: true, persist: true);
                return;
            }
        }

        Undock(clampToWorkArea: true, persist: true);
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isApplyingConfig || !IsLoaded || _isCollapsed || _isAnimating)
        {
            return;
        }

        if (_dockEdge != DockEdge.None)
        {
            var workArea = GetActiveWorkArea();
            var (dockLeft, dockTop) = ComputeDockedCoordinates(_dockEdge, workArea);
            _isApplyingConfig = true;
            try
            {
                Left = dockLeft;
                Top = dockTop;
                _expandedLeft = dockLeft;
                _expandedTop = dockTop;
            }
            finally
            {
                _isApplyingConfig = false;
            }
        }

        RestartBoundsSaveDebounce();
        MessageScrollViewer.ScrollToBottom();
    }

    private void MainWindow_LocationChanged(object? sender, EventArgs e)
    {
        if (_isApplyingConfig || !IsLoaded || double.IsNaN(Left) || double.IsNaN(Top))
        {
            return;
        }

        if (_isDragging)
        {
            if (_configService.Current.SnapToEdges)
            {
                var workArea = GetActiveWorkArea();
                UpdateSnapPreview(DetectSnapEdge(workArea));
            }
            return;
        }

        if (_isAnimating || _isCollapsed)
        {
            return;
        }

        RestartBoundsSaveDebounce();
    }

    private void RestartBoundsSaveDebounce()
    {
        _saveBoundsDebounceTimer.Stop();
        _saveBoundsDebounceTimer.Start();
    }

    private void SaveBoundsDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _saveBoundsDebounceTimer.Stop();
        if (_isCollapsed || _isDragging || _isAnimating || double.IsNaN(Left) || double.IsNaN(Top))
        {
            return;
        }

        _configService.Update(cfg =>
        {
            cfg.WindowWidth = Math.Round(EffectiveWidth);
            cfg.WindowHeight = Math.Round(EffectiveHeight);
            cfg.Left = Math.Round(Left);
            cfg.Top = Math.Round(Top);
            cfg.DockEdge = _dockEdge;
        }, raiseEvent: false);
    }

    private void DockMenuButton_Click(object sender, RoutedEventArgs e)
    {
        WindowContextMenu.PlacementTarget = DockMenuButton;
        WindowContextMenu.IsOpen = true;
    }

    private void AutoHideToggleButton_Click(object sender, RoutedEventArgs e)
    {
        SetAutoHide(!_configService.Current.AutoHideWhenDocked);
    }

    private void HideWindowButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void WindowContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        _isContextMenuOpen = true;
        _autoHideTimer.Stop();

        MenuDockNone.IsChecked = _dockEdge == DockEdge.None;
        MenuDockLeft.IsChecked = _dockEdge == DockEdge.Left;
        MenuDockRight.IsChecked = _dockEdge == DockEdge.Right;
        MenuDockTop.IsChecked = _dockEdge == DockEdge.Top;
        MenuDockBottom.IsChecked = _dockEdge == DockEdge.Bottom;

        MenuSnapToEdges.IsChecked = _configService.Current.SnapToEdges;
        MenuAutoHide.IsChecked = _configService.Current.AutoHideWhenDocked;
        MenuToggleCollapse.IsEnabled = _dockEdge != DockEdge.None;
        MenuToggleCollapse.Header = _isCollapsed ? "立即展开" : "立即收起";
    }

    private void WindowContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        _isContextMenuOpen = false;
        if (_dockEdge != DockEdge.None
            && _configService.Current.AutoHideWhenDocked
            && !ScreenHelper.IsCursorInsideWindow(this))
        {
            ScheduleAutoHide(TimeSpan.FromMilliseconds(_configService.Current.AutoHideDelayMs));
        }
    }

    private void MenuDockEdge_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem { Tag: string tag } && Enum.TryParse<DockEdge>(tag, out var edge))
        {
            DockToEdge(edge, animate: true, persist: true);
        }
    }

    private void MenuSnapToEdges_Click(object sender, RoutedEventArgs e)
    {
        _configService.Update(cfg => cfg.SnapToEdges = MenuSnapToEdges.IsChecked, raiseEvent: true);
    }

    private void MenuAutoHide_Click(object sender, RoutedEventArgs e)
    {
        SetAutoHide(MenuAutoHide.IsChecked);
    }

    private void MenuToggleCollapse_Click(object sender, RoutedEventArgs e) => ToggleCollapse();
    private void MenuClearScreen_Click(object sender, RoutedEventArgs e) => _messageStore.ClearDisplay();
    private void MenuHideWindow_Click(object sender, RoutedEventArgs e) => Hide();

    private void NotifyDockStateChanged()
    {
        DockStateChanged?.Invoke(_dockEdge, _configService.Current.AutoHideWhenDocked, _isCollapsed);
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase)
            {
                return true;
            }
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
