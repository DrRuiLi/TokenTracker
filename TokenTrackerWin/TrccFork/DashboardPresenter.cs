using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TokenTrackerWin.TrccFork;

/// <summary>
/// Brings the borderless dashboard back after a long hide. WindowStyle.None drops
/// WS_EX_APPWINDOW on Hide(), so a later Show() has no taskbar button and can sit
/// off-screen while WPF still reports the window as visible.
/// </summary>
internal static class DashboardPresenter
{
    private const int GwlExstyle = -20;
    private const int WsExAppwindow = 0x00040000;
    private const int WsExToolwindow = 0x00000080;
    private const uint SwpNomove = 0x0002;
    private const uint SwpNosize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFramechanged = 0x0020;
    private const int SwRestore = 9;

    public static void Present(Window window, bool restoreTaskbarButton)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        if (!IsOnScreen(window))
            CenterOnWorkArea(window);

        if (restoreTaskbarButton)
        {
            window.ShowInTaskbar = false;
            window.ShowInTaskbar = true;
        }
        else
            window.ShowInTaskbar = true;

        if (!window.IsVisible) window.Show();

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != 0) ApplyAppWindowStyle(hwnd);
        window.Activate();
        if (hwnd != 0)
        {
            ShowWindow(hwnd, SwRestore);
            SetForegroundWindow(hwnd);
        }

        window.Topmost = true;
        window.Topmost = false;
    }

    public static bool IsForeground(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        return hwnd != 0 && GetForegroundWindow() == hwnd;
    }

    private static bool IsOnScreen(Window window)
    {
        if (!double.IsFinite(window.Left) || !double.IsFinite(window.Top)
            || !double.IsFinite(window.Width) || !double.IsFinite(window.Height))
            return false;
        if (window.Width < 40 || window.Height < 40) return false;
        var bounds = new Rect(window.Left, window.Top, window.Width, window.Height);
        var desktop = new Rect(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);
        return desktop.IntersectsWith(bounds);
    }

    private static void CenterOnWorkArea(Window window)
    {
        var wa = SystemParameters.WorkArea;
        var width = double.IsFinite(window.Width) && window.Width >= 40
            ? window.Width
            : Math.Min(1100, wa.Width * 0.8);
        var height = double.IsFinite(window.Height) && window.Height >= 40
            ? window.Height
            : Math.Min(720, wa.Height * 0.8);
        window.WindowState = WindowState.Normal;
        window.Width = width;
        window.Height = height;
        window.Left = wa.Left + Math.Max(0, (wa.Width - width) / 2);
        window.Top = wa.Top + Math.Max(0, (wa.Height - height) / 2);
    }

    private static void ApplyAppWindowStyle(nint hwnd)
    {
        var ex = GetWindowLong(hwnd, GwlExstyle);
        var want = (ex | WsExAppwindow) & ~WsExToolwindow;
        if (ex == want) return;
        SetWindowLong(hwnd, GwlExstyle, want);
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, SwpNomove | SwpNosize | SwpNoZOrder | SwpFramechanged);
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hWnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);
}
