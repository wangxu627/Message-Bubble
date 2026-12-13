using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;

namespace MessageBubble.Services;

public static class ScreenHelper
{
    public static Rect GetWorkAreaDip(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var screen = hwnd != IntPtr.Zero ? Screen.FromHandle(hwnd) : Screen.PrimaryScreen;
        return ScreenWorkingAreaToDip(window, screen);
    }

    public static Rect GetWorkAreaForPointDip(Window window, double dipX, double dipY)
    {
        var toDevice = GetTransformToDevice(window);
        var pxPoint = toDevice.Transform(new System.Windows.Point(dipX, dipY));
        var screen = Screen.FromPoint(new System.Drawing.Point((int)Math.Round(pxPoint.X), (int)Math.Round(pxPoint.Y)));
        return ScreenWorkingAreaToDip(window, screen);
    }

    public static bool IsVisibleOnAnyScreen(Window window, double left, double top, double width, double height)
    {
        var windowRect = new Rect(left, top, Math.Max(40, width), Math.Max(30, height));
        var fromDevice = GetTransformFromDevice(window);

        foreach (var screen in Screen.AllScreens)
        {
            var area = RectToDip(screen.WorkingArea, fromDevice);
            var intersection = Rect.Intersect(windowRect, area);
            if (!intersection.IsEmpty && intersection.Width >= 40 && intersection.Height >= 30)
            {
                return true;
            }
        }

        var fallback = SystemParameters.WorkArea;
        var fallbackIntersection = Rect.Intersect(windowRect, fallback);
        return !fallbackIntersection.IsEmpty && fallbackIntersection.Width >= 40 && fallbackIntersection.Height >= 30;
    }

    public static bool IsCursorInsideWindow(Window window, double marginDip = 6.0)
    {
        if (!GetCursorPos(out var pt))
        {
            return false;
        }

        var fromDevice = GetTransformFromDevice(window);
        var dipPt = fromDevice.Transform(new System.Windows.Point(pt.X, pt.Y));

        var width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        var height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        var bounds = new Rect(
            window.Left - marginDip,
            window.Top - marginDip,
            width + marginDip * 2,
            height + marginDip * 2);

        return bounds.Contains(dipPt);
    }

    private static Rect ScreenWorkingAreaToDip(Window window, Screen? screen)
    {
        if (screen is null)
        {
            return SystemParameters.WorkArea;
        }

        var fromDevice = GetTransformFromDevice(window);
        return RectToDip(screen.WorkingArea, fromDevice);
    }

    private static Rect RectToDip(System.Drawing.Rectangle rect, Matrix fromDevice)
    {
        var topLeft = fromDevice.Transform(new System.Windows.Point(rect.Left, rect.Top));
        var bottomRight = fromDevice.Transform(new System.Windows.Point(rect.Right, rect.Bottom));
        return new Rect(topLeft, bottomRight);
    }

    private static Matrix GetTransformFromDevice(Visual visual)
    {
        var source = PresentationSource.FromVisual(visual);
        return source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
    }

    private static Matrix GetTransformToDevice(Visual visual)
    {
        var source = PresentationSource.FromVisual(visual);
        return source?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
}
