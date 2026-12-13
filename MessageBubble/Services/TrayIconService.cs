using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MessageBubble.Models;

namespace MessageBubble.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _toggleVisibleItem;
    private readonly ToolStripMenuItem _dockNoneItem;
    private readonly ToolStripMenuItem _dockLeftItem;
    private readonly ToolStripMenuItem _dockRightItem;
    private readonly ToolStripMenuItem _dockTopItem;
    private readonly ToolStripMenuItem _dockBottomItem;
    private readonly ToolStripMenuItem _autoHideItem;
    private readonly ToolStripMenuItem _toggleCollapseItem;
    private readonly Icon _icon;
    private bool _disposed;

    public event Action? ToggleWindowRequested;
    public event Action? ClearScreenRequested;
    public event Action? OpenSettingsRequested;
    public event Action? OpenLogsRequested;
    public event Action? ExitRequested;
    public event Action<DockEdge>? DockEdgeSelected;
    public event Action<bool>? AutoHideToggled;
    public event Action? ToggleCollapseRequested;

    public Func<bool>? IsWindowVisibleProvider { get; set; }
    public Func<(DockEdge Edge, bool AutoHide, bool IsCollapsed)>? DockStateProvider { get; set; }

    public TrayIconService(string tooltipText)
    {
        _icon = CreateChatBubbleIcon();
        _menu = new ContextMenuStrip();

        _toggleVisibleItem = new ToolStripMenuItem("隐藏窗口", null, (_, _) => ToggleWindowRequested?.Invoke());
        var clearItem = new ToolStripMenuItem("清空屏幕", null, (_, _) => ClearScreenRequested?.Invoke());

        var dockMenu = new ToolStripMenuItem("停靠位置 (Dock)");
        _dockNoneItem = new ToolStripMenuItem("自由浮动", null, (_, _) => DockEdgeSelected?.Invoke(DockEdge.None));
        _dockLeftItem = new ToolStripMenuItem("停靠左侧", null, (_, _) => DockEdgeSelected?.Invoke(DockEdge.Left));
        _dockRightItem = new ToolStripMenuItem("停靠右侧", null, (_, _) => DockEdgeSelected?.Invoke(DockEdge.Right));
        _dockTopItem = new ToolStripMenuItem("停靠顶部", null, (_, _) => DockEdgeSelected?.Invoke(DockEdge.Top));
        _dockBottomItem = new ToolStripMenuItem("停靠底部", null, (_, _) => DockEdgeSelected?.Invoke(DockEdge.Bottom));
        _autoHideItem = new ToolStripMenuItem("贴边自动隐藏", null, (_, _) =>
        {
            if (_autoHideItem is not null)
            {
                AutoHideToggled?.Invoke(!_autoHideItem.Checked);
            }
        });
        _toggleCollapseItem = new ToolStripMenuItem("收起 / 展开", null, (_, _) => ToggleCollapseRequested?.Invoke());

        dockMenu.DropDownItems.AddRange(
        [
            _dockNoneItem,
            _dockLeftItem,
            _dockRightItem,
            _dockTopItem,
            _dockBottomItem,
            new ToolStripSeparator(),
            _autoHideItem,
            _toggleCollapseItem
        ]);

        var settingsItem = new ToolStripMenuItem("设置", null, (_, _) => OpenSettingsRequested?.Invoke());
        var logsItem = new ToolStripMenuItem("日志", null, (_, _) => OpenLogsRequested?.Invoke());
        var exitItem = new ToolStripMenuItem("退出", null, (_, _) => ExitRequested?.Invoke());

        _menu.Items.Add(_toggleVisibleItem);
        _menu.Items.Add(dockMenu);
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

        var (edge, autoHide, isCollapsed) = DockStateProvider?.Invoke() ?? (DockEdge.None, true, false);
        _dockNoneItem.Checked = edge == DockEdge.None;
        _dockLeftItem.Checked = edge == DockEdge.Left;
        _dockRightItem.Checked = edge == DockEdge.Right;
        _dockTopItem.Checked = edge == DockEdge.Top;
        _dockBottomItem.Checked = edge == DockEdge.Bottom;
        _autoHideItem.Checked = autoHide;
        _toggleCollapseItem.Enabled = edge != DockEdge.None;
        _toggleCollapseItem.Text = isCollapsed ? "立即展开" : "立即收起";
    }

    private void NotifyIcon_MouseUp(object? sender, MouseEventArgs e)
    {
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

            PointF[] tail =
            [
                new PointF(9, 23),
                new PointF(7, 29),
                new PointF(15, 24)
            ];
            g.FillPolygon(bgBrush, tail);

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
