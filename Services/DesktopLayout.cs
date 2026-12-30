using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskTodoWidget.Services;

internal static class DesktopLayout
{
    public static Rect WorkAreaForWindow(Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var area = Forms.Screen.FromHandle(handle).WorkingArea;
        return LogicalWorkArea(new Rect(area.Left, area.Top, area.Width, area.Height), VisualTreeHelper.GetDpi(window));
    }

    internal static Rect LogicalWorkArea(Rect pixels, DpiScale dpi)
        => new(pixels.Left / dpi.DpiScaleX, pixels.Top / dpi.DpiScaleY,
            pixels.Width / dpi.DpiScaleX, pixels.Height / dpi.DpiScaleY);

    internal static Point ClampOrigin(Rect area, Size size, double left, double top)
        => new(Math.Clamp(double.IsFinite(left) ? left : area.Left, area.Left, Math.Max(area.Left, area.Right - size.Width)),
            Math.Clamp(double.IsFinite(top) ? top : area.Top, area.Top, Math.Max(area.Top, area.Bottom - size.Height)));

    // The new monitor and WPF's layout bounds settle after WM_DPICHANGED returns.
    public static void OnDpiChange(Window window, Action fit)
        => window.DpiChanged += (_, _) => window.Dispatcher.BeginInvoke(() =>
        {
            if (window.IsLoaded && window.WindowState == WindowState.Normal) fit();
        }, DispatcherPriority.Loaded);

    public static void FitDialog(Window window)
    {
        var area = WorkAreaForWindow(window);
        var width = Math.Max(240, area.Width - 20);
        var height = Math.Max(240, area.Height - 20);
        window.MinWidth = Math.Min(window.MinWidth, width);
        window.MinHeight = Math.Min(window.MinHeight, height);
        window.MaxWidth = width;
        window.MaxHeight = height;
        ClampWindow(window);
    }

    public static void ClampWindow(Window window)
    {
        var area = WorkAreaForWindow(window);
        window.UpdateLayout();
        var width = window.ActualWidth > 0 ? window.ActualWidth : double.IsFinite(window.Width) ? window.Width : 420;
        var height = window.ActualHeight > 0 ? window.ActualHeight : double.IsFinite(window.Height) ? window.Height : 300;
        var origin = ClampOrigin(area, new Size(width, height), window.Left, window.Top);
        if (window.Left != origin.X) window.Left = origin.X;
        if (window.Top != origin.Y) window.Top = origin.Y;
    }
}
