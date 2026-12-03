using System.Windows;
using MessageBubble.Services;
using MessageBubble.Protocol;

namespace MessageBubble.Views;

public partial class SettingsWindow : Window
{
    private readonly ConfigService _configService;
    private readonly MainWindow _mainWindow;
    private readonly double _initialOpacity;
    private bool _saved;

    public SettingsWindow(ConfigService configService, MainWindow mainWindow)
    {
        InitializeComponent();

        _configService = configService;
        _mainWindow = mainWindow;

        var cfg = _configService.Current;
        _initialOpacity = cfg.Opacity;

        WidthTextBox.Text = ((int)Math.Round(_mainWindow.ActualWidth > 0 ? _mainWindow.ActualWidth : cfg.WindowWidth)).ToString();
        HeightTextBox.Text = ((int)Math.Round(_mainWindow.ActualHeight > 0 ? _mainWindow.ActualHeight : cfg.WindowHeight)).ToString();
        OpacitySlider.Value = Math.Round(cfg.Opacity * 100);
        OpacityValueText.Text = $"{(int)Math.Round(OpacitySlider.Value)}%";
        ServerUrlTextBox.Text = cfg.ServerUrl;
        ExcludedTypesTextBox.Text = string.Join(", ", cfg.ExcludedTypes);

        Closed += SettingsWindow_Closed;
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
        _configService.Update(cfg =>
        {
            cfg.Left = Math.Round(_mainWindow.Left);
            cfg.Top = Math.Round(_mainWindow.Top);
        }, raiseEvent: false);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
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

        if (!EventStream.TryGetServerUri(ServerUrlTextBox.Text, out var server))
        {
            System.Windows.MessageBox.Show(this, "请输入 HTTP 或 HTTPS 服务端地址，例如 http://127.0.0.1:18520。",
                "参数校验", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var opacity = Math.Clamp(Math.Round(OpacitySlider.Value) / 100.0, 0.10, 1.0);
        var excludedTypes = ExcludedTypesTextBox.Text.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _configService.Update(cfg =>
        {
            cfg.WindowWidth = Math.Round(width);
            cfg.WindowHeight = Math.Round(height);
            cfg.Opacity = opacity;
            cfg.ServerUrl = server.GetLeftPart(UriPartial.Authority);
            cfg.ExcludedTypes = excludedTypes;
        });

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
