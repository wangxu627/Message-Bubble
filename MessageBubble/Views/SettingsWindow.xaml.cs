using System.Windows;
using System.Windows.Controls;
using MessageBubble.Models;
using MessageBubble.Services;

namespace MessageBubble.Views;

public partial class SettingsWindow : Window
{
    private readonly ConfigService _configService;
    private readonly MainWindow _mainWindow;
    private readonly ApiHostService _apiHostService;
    private readonly double _initialOpacity;
    private bool _saved;

    public SettingsWindow(ConfigService configService, MainWindow mainWindow, ApiHostService apiHostService)
    {
        InitializeComponent();

        _configService = configService;
        _mainWindow = mainWindow;
        _apiHostService = apiHostService;

        var cfg = _configService.Current;
        _initialOpacity = cfg.Opacity;

        WidthTextBox.Text = ((int)Math.Round(_mainWindow.ActualWidth > 0 ? _mainWindow.ActualWidth : cfg.WindowWidth)).ToString();
        HeightTextBox.Text = ((int)Math.Round(_mainWindow.ActualHeight > 0 ? _mainWindow.ActualHeight : cfg.WindowHeight)).ToString();
        OpacitySlider.Value = Math.Round(cfg.Opacity * 100);
        OpacityValueText.Text = $"{(int)Math.Round(OpacitySlider.Value)}%";
        PortTextBox.Text = cfg.ApiPort.ToString();
        ApiKeyTextBox.Text = cfg.ApiKey;
        SnapToEdgesCheckBox.IsChecked = cfg.SnapToEdges;
        AutoHideCheckBox.IsChecked = cfg.AutoHideWhenDocked;
        SelectDockEdge(_mainWindow.CurrentDockEdge);
        ApiEndpointHint.Text = $"POST http://{cfg.BindHost}:{cfg.ApiPort}/api/messages";

        PortTextBox.TextChanged += (_, _) =>
        {
            if (int.TryParse(PortTextBox.Text.Trim(), out var p) && p is >= 1024 and <= 65535)
            {
                ApiEndpointHint.Text = $"POST http://{_configService.Current.BindHost}:{p}/api/messages";
            }
        };

        Closed += SettingsWindow_Closed;
    }

    private void SelectDockEdge(DockEdge edge)
    {
        var targetTag = edge.ToString();
        foreach (ComboBoxItem item in DockEdgeComboBox.Items)
        {
            if (string.Equals(item.Tag?.ToString(), targetTag, StringComparison.OrdinalIgnoreCase))
            {
                DockEdgeComboBox.SelectedItem = item;
                return;
            }
        }
        DockEdgeComboBox.SelectedIndex = 0;
    }

    private DockEdge GetSelectedDockEdge()
    {
        if (DockEdgeComboBox.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<DockEdge>(tag, out var edge))
        {
            return edge;
        }
        return DockEdge.None;
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
        {
            return;
        }

        var pct = Math.Clamp(Math.Round(e.NewValue), 10, 100);
        OpacityValueText.Text = $"{(int)pct}%";

        // Live preview opacity on the floating window
        var previewCfg = _configService.Current.Clone();
        previewCfg.WindowWidth = _mainWindow.ActualWidth > 0 ? _mainWindow.ActualWidth : previewCfg.WindowWidth;
        previewCfg.WindowHeight = _mainWindow.ActualHeight > 0 ? _mainWindow.ActualHeight : previewCfg.WindowHeight;
        previewCfg.Opacity = pct / 100.0;
        _mainWindow.ApplyConfig(previewCfg, setPosition: false);
    }

    private void ResetPosition_Click(object sender, RoutedEventArgs e)
    {
        _mainWindow.PositionBottomRight();
        SelectDockEdge(DockEdge.None);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(WidthTextBox.Text.Trim(), out var width) || width is < 180 or > 1600)
        {
            System.Windows.MessageBox.Show(this, "请输入有效的窗口宽度（180 ~ 1600 px）。", "参数校验", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!double.TryParse(HeightTextBox.Text.Trim(), out var height) || height is < 80 or > 1200)
        {
            System.Windows.MessageBox.Show(this, "请输入有效的窗口高度（80 ~ 1200 px）。", "参数校验", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(PortTextBox.Text.Trim(), out var port) || port is < 1024 or <= 0 or > 65535)
        {
            System.Windows.MessageBox.Show(this, "请输入有效的端口号（1024 ~ 65535）。", "参数校验", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var oldPort = _configService.Current.ApiPort;
        var opacity = Math.Clamp(Math.Round(OpacitySlider.Value) / 100.0, 0.10, 1.0);
        var selectedEdge = GetSelectedDockEdge();
        var snapToEdges = SnapToEdgesCheckBox.IsChecked ?? true;
        var autoHide = AutoHideCheckBox.IsChecked ?? true;
        var apiKey = ApiKeyTextBox.Text.Trim();

        if (port != oldPort)
        {
            try
            {
                await _apiHostService.StartAsync(_configService.Current.BindHost, port);
                _mainWindow.SetApiStatus(true);
            }
            catch (Exception ex)
            {
                try
                {
                    await _apiHostService.StartAsync(_configService.Current.BindHost, oldPort);
                    _mainWindow.SetApiStatus(true);
                }
                catch
                {
                    _mainWindow.SetApiStatus(false);
                }

                System.Windows.MessageBox.Show(
                    this,
                    $"无法绑定端口 {port}：{ex.Message}\n已恢复原端口 {oldPort}。",
                    "端口启动失败",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }
        }

        _configService.Update(cfg =>
        {
            cfg.WindowWidth = Math.Round(width);
            cfg.WindowHeight = Math.Round(height);
            cfg.Opacity = opacity;
            cfg.ApiPort = port;
            cfg.ApiKey = apiKey;
            cfg.SnapToEdges = snapToEdges;
            cfg.AutoHideWhenDocked = autoHide;
            cfg.DockEdge = selectedEdge;
        });

        _mainWindow.DockToEdge(selectedEdge, animate: true, persist: true);

        _saved = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void SettingsWindow_Closed(object? sender, EventArgs e)
    {
        if (!_saved)
        {
            // Revert live opacity preview if cancelled
            var revert = _configService.Current.Clone();
            revert.Opacity = _initialOpacity;
            _mainWindow.ApplyConfig(revert, setPosition: false);
        }
    }
}
