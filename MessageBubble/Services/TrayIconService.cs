using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MessageBubble.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _toggleVisibleItem;
    private readonly Icon _icon;
    private bool _disposed;

    public event Action? ToggleWindowRequested;
    public event Action? ClearScreenRequested;
    public event Action? OpenSettingsRequested;
    public event Action? OpenLogsRequested;
    public event Action? ExitRequested;

    public Func<bool>? IsWindowVisibleProvider { get; set; }

    public TrayIconService(string tooltipText)
    {
        _icon = CreateChatBubbleIcon();
        _menu = new ContextMenuStrip();

        _toggleVisibleItem = new ToolStripMenuItem("隐藏窗口", null, (_, _) => ToggleWindowRequested?.Invoke());
        var clearItem = new ToolStripMenuItem("清空屏幕", null, (_, _) => ClearScreenRequested?.Invoke());
        var settingsItem = new ToolStripMenuItem("设置", null, (_, _) => OpenSettingsRequested?.Invoke());
        var logsItem = new ToolStripMenuItem("日志", null, (_, _) => OpenLogsRequested?.Invoke());
        var exitItem = new ToolStripMenuItem("退出", null, (_, _) => ExitRequested?.Invoke());

        _menu.Items.Add(_toggleVisibleItem);
        _menu.Items.Add(clearItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(logsItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _menu.Opening += (_, _) => UpdateMenuLabels();

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = tooltipText.Length > 63 ? tooltipText[..63] : tooltipText,
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.MouseUp += NotifyIcon_MouseUp;
        _notifyIcon.DoubleClick += (_, _) => ToggleWindowRequested?.Invoke();
    }

    public void UpdateTooltip(string text)
    {
        _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void ShowNotification(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        _notifyIcon.ShowBalloonTip(3000, title, message, icon);
    }

    private void UpdateMenuLabels()
    {
        var visible = IsWindowVisibleProvider?.Invoke() ?? true;
        _toggleVisibleItem.Text = visible ? "隐藏窗口" : "显示窗口";
    }

    private void NotifyIcon_MouseUp(object? sender, MouseEventArgs e)
    {
        // Support left-click opening the tray menu directly (as requested: "点击有设置，日志，退出几个菜单")
        if (e.Button == MouseButtons.Left)
        {
            UpdateMenuLabels();
            var mi = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
            mi?.Invoke(_notifyIcon, null);
        }
    }

    private static Icon CreateChatBubbleIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new LinearGradientBrush(
                new Rectangle(2, 2, 28, 28),
                Color.FromArgb(255, 37, 99, 235),
                Color.FromArgb(255, 29, 78, 216),
                LinearGradientMode.ForwardDiagonal);

            using var bubblePath = CreateRoundedRect(new RectangleF(3, 4, 26, 20), 6f);
            g.FillPath(bgBrush, bubblePath);

            // Speech bubble tail
            PointF[] tail =
            [
                new PointF(9, 23),
                new PointF(7, 29),
                new PointF(15, 24)
            ];
            g.FillPolygon(bgBrush, tail);

            // Message lines inside the bubble
            using var pen = new Pen(Color.White, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 9, 11, 23, 11);
            g.DrawLine(pen, 9, 17, 19, 17);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }
}
