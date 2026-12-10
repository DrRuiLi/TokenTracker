using System.Drawing;
using Microsoft.Win32;

namespace TokenTrackerWin.TrccFork.MetricsBar;

/// <summary>Embeds the metrics form inside explorer's taskbar band (Win11 SetParent pattern).</summary>
internal sealed class TaskbarEmbedder
{
    private static readonly bool IsWin11 =
        Environment.OSVersion.Version >= new Version(10, 0, 22000);

    private nint _hTaskbar;
    private nint _hTray;
    private Rectangle _taskbarRect;
    private int _taskbarHeight = 48;
    private Color _chromaKey = Color.FromArgb(40, 40, 41);
    private bool _light;
    private bool _layerReady;
    private uint _appliedKey;
    private bool _hasPlaced;
    private bool _loggedHung;
    private int _lastX = int.MinValue;
    private int _lastY;
    private int _lastPhysW;
    private int _lastPhysH;
    private int _basisClientW;
    private int _basisClientH;
    private int _basisPhysW;
    private int _basisPhysH;
    private nint _basisParent;

    public Color ChromaKey => _chromaKey;
    public int TaskbarHeight => _taskbarHeight;
    public bool HasPlaced => _hasPlaced;
    public Rectangle TaskbarRectangle => _taskbarRect;

    public void RefreshHandles()
    {
        var taskbar = TaskbarNative.FindWindow("Shell_TrayWnd", null);
        // GetWindowRect / SetParent send messages into explorer. If the shell is
        // already wedged, joining that wait freezes this process too — and because
        // the metrics window is a child of the taskbar, explorer then waits on us.
        if (taskbar != 0 && TaskbarNative.IsHungAppWindow(taskbar))
        {
            if (!_loggedHung)
            {
                _loggedHung = true;
                Diag.Log("metrics-bar", "taskbar is not responding; leaving it alone");
            }
            return;
        }

        _loggedHung = false;
        if (taskbar != _hTaskbar)
            ResetPlacementBasis();
        _hTaskbar = taskbar;
        _hTray = _hTaskbar != 0
            ? TaskbarNative.FindWindowEx(_hTaskbar, 0, "TrayNotifyWnd", null)
            : 0;
        UpdateTaskbarRect();
        UpdateTheme();
    }

    /// <summary>Drop cached shell HWNDs after Explorer rebuilds the taskbar.</summary>
    public void ForgetShell()
    {
        _hTaskbar = 0;
        _hTray = 0;
        _layerReady = false;
        _loggedHung = false;
        ResetPlacementBasis();
    }

    public bool ShellResponsive()
    {
        if (_hTaskbar == 0 || !TaskbarNative.IsWindow(_hTaskbar))
            RefreshHandles();
        return _hTaskbar != 0
            && TaskbarNative.IsWindow(_hTaskbar)
            && !TaskbarNative.IsHungAppWindow(_hTaskbar);
    }

    public void UpdateTaskbarRect()
    {
        if (_hTaskbar == 0 || !TaskbarNative.GetWindowRect(_hTaskbar, out var r))
        {
            _taskbarRect = Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
            _taskbarHeight = 48;
            return;
        }

        var phys = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
        var screen = Screen.FromHandle(_hTaskbar);
        var work = screen.WorkingArea;
        var full = screen.Bounds;
        var reservedBottom = full.Bottom - work.Bottom;

        if (reservedBottom > 2)
            _taskbarRect = new Rectangle(phys.Left, work.Bottom, phys.Width, reservedBottom);
        else if (IsWin11 && phys.Width >= phys.Height)
        {
            var dpi = GetTaskbarDpi();
            var standard = (int)Math.Round(48.0 * dpi / 96.0);
            if (phys.Height > standard * 0.8)
                _taskbarRect = new Rectangle(phys.Left, phys.Bottom - standard, phys.Width, standard);
            else
                _taskbarRect = phys;
        }
        else
            _taskbarRect = phys;

        _taskbarHeight = Math.Max(24, _taskbarRect.Height);
    }

    public void UpdateTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            // Taskbar paint follows the system theme. AppsUseLightTheme is often
            // light while the taskbar stays dark, and mixing them paints the wrong key.
            _light = key?.GetValue("SystemUsesLightTheme") is int system && system == 1;
        }
        catch
        {
            _light = false;
        }

        _chromaKey = _light ? Color.FromArgb(210, 210, 211) : Color.FromArgb(40, 40, 41);
    }

    /// <returns>true when the color key changed and the window must repaint.</returns>
    public bool ApplyLayeredStyle(MetricsBarForm form)
    {
        var changed = form.BackColor.ToArgb() != _chromaKey.ToArgb();
        if (changed)
            form.BackColor = _chromaKey;
        if (!form.IsHandleCreated) return changed;

        var key = (uint)(_chromaKey.R | (_chromaKey.G << 8) | (_chromaKey.B << 16));
        if (_layerReady && _appliedKey == key) return changed;

        // Color key only. Combining LWA_ALPHA punches a tinted slab through the taskbar.
        TaskbarNative.SetLayeredWindowAttributes(form.Handle, key, 0, TaskbarNative.LwaColorkey);
        _appliedKey = key;
        _layerReady = true;
        return true;
    }

    /// <summary>Client pixels between the taskbar's left edge and the tray, minus the gap.</summary>
    public int AvailableClientWidth()
    {
        if (_hTray == 0 || _hTaskbar == 0) return 0;
        if (!TaskbarNative.GetWindowRect(_hTray, out var tr)) return 0;
        if (!TaskbarNative.GetWindowRect(_hTaskbar, out var parent)) return 0;
        var dpi = Math.Max(96, GetTaskbarDpi());
        var gap = Math.Max(4, dpi * 6 / 96);
        var phys = tr.left - parent.left - gap;
        if (phys < 48) return 0;
        if (_basisClientW > 8 && _basisPhysW > 8)
            return Math.Max(48, (int)Math.Round(phys * (_basisClientW / (double)_basisPhysW)));
        return Math.Max(48, phys * 96 / dpi);
    }

    public bool Attach(MetricsBarForm form)
    {
        if (!ShellResponsive() || !form.IsHandleCreated) return false;
        if (TaskbarNative.GetParent(form.Handle) == _hTaskbar) return true;

        TaskbarNative.SetParent(form.Handle, _hTaskbar);
        ApplyChildStyle(form.Handle);
        var parent = TaskbarNative.GetParent(form.Handle);
        var ok = parent == _hTaskbar;
        if (!ok)
            Diag.Log("metrics-bar", $"SetParent failed parent={parent} taskbar={_hTaskbar}");
        else
            ResetPlacementBasis();
        return ok;
    }

    private static void ApplyChildStyle(nint hwnd)
    {
        var style = TaskbarNative.GetWindowLong(hwnd, TaskbarNative.GwlStyle);
        style &= unchecked((int)~0x80000000);
        style &= ~(TaskbarNative.WsCaption | TaskbarNative.WsThickFrame | TaskbarNative.WsSysmenu
                   | TaskbarNative.WsMinimizebox | TaskbarNative.WsMaximizebox | TaskbarNative.WsBorder);
        style |= TaskbarNative.WsChild | TaskbarNative.WsVisible | TaskbarNative.WsClipSiblings;
        TaskbarNative.SetWindowLong(hwnd, TaskbarNative.GwlStyle, style);

        var ex = TaskbarNative.GetWindowLong(hwnd, TaskbarNative.GwlExstyle);
        ex |= TaskbarNative.WsExLayered | TaskbarNative.WsExToolwindow | TaskbarNative.WsExNoactivate;
        ex &= ~0x00040000; // WS_EX_APPWINDOW
        TaskbarNative.SetWindowLong(hwnd, TaskbarNative.GwlExstyle, ex);

        TaskbarNative.SetWindowPos(
            hwnd, 0, 0, 0, 0, 0,
            TaskbarNative.SwpNomove | TaskbarNative.SwpNosize | TaskbarNative.SwpNoZOrder
            | TaskbarNative.SwpFramechanged | TaskbarNative.SwpNoActivate);
    }

    /// <summary>
    /// Moves the child so its client area matches <paramref name="clientWidth"/> x
    /// <paramref name="clientHeight"/> (the pixels OnPaint and TextRenderer share).
    /// Returns false when the window is already there, so a value refresh does not
    /// call SetWindowPos.
    /// </summary>
    public bool Place(MetricsBarForm form, int clientWidth, int clientHeight)
    {
        if (!form.IsHandleCreated || !ShellResponsive()) return false;
        if (TaskbarNative.GetParent(form.Handle) != _hTaskbar)
            Attach(form);
        if (_basisParent != _hTaskbar)
            ResetPlacementBasis();

        var wantW = Math.Max(8, clientWidth);
        var wantH = Math.Max(16, clientHeight);
        var physW = ToPhysical(wantW, _basisClientW, _basisPhysW);
        var physH = ToPhysical(wantH, _basisClientH, _basisPhysH);

        if (!TryClientOrigin(physW, out var x, out var y))
            return false;
        if (!TryClampChild(x, y, physW, physH, out x, out y, out physW, out physH))
            return false;

        // Same HWND rectangle as last time: SetWindowPos would only flash.
        if (_hasPlaced && x == _lastX && y == _lastY && physW == _lastPhysW && physH == _lastPhysH)
            return false;

        TaskbarNative.SetWindowPos(
            form.Handle, 0, x, y, physW, physH,
            TaskbarNative.SwpNoZOrder | TaskbarNative.SwpNoActivate);

        _lastX = x;
        _lastY = y;
        _lastPhysW = physW;
        _lastPhysH = physH;
        RememberBasis(form, physW, physH);
        _hasPlaced = true;
        return true;
    }

    /// <summary>
    /// Keeps the child inside the taskbar and to the left of the clock/tray.
    /// The color-key window used to grow with a bad DPI ratio until it punched
    /// the taskbar out, which looks like the taskbar disappeared.
    /// </summary>
    private bool TryClampChild(
        int x, int y, int width, int height,
        out int cx, out int cy, out int cw, out int ch)
    {
        cx = cy = cw = ch = 0;
        if (!TaskbarNative.GetWindowRect(_hTaskbar, out var band)) return false;
        var parentW = band.right - band.left;
        var parentH = band.bottom - band.top;
        if (parentW < 16 || parentH < 16) return false;

        var trayLeft = parentW;
        if (_hTray != 0 && TaskbarNative.GetWindowRect(_hTray, out var tray))
        {
            var dpi = Math.Max(96, GetTaskbarDpi());
            var gap = Math.Max(4, dpi * 6 / 96);
            trayLeft = tray.left - gap - band.left;
        }

        // Cap the bar to the visible band, but keep the full shell window as the
        // box. Clamping against the band height alone pulls a bottom-aligned bar
        // up to y=0, into the part of Shell_TrayWnd that is not the taskbar.
        if (_taskbarHeight > 0 && height > _taskbarHeight) height = _taskbarHeight;
        return TryClampChild(x, y, width, height, parentW, parentH, trayLeft, out cx, out cy, out cw, out ch);
    }

    internal static bool TryClampChild(
        int x, int y, int width, int height,
        int parentWidth, int parentHeight, int trayLeft,
        out int cx, out int cy, out int cw, out int ch)
    {
        cx = cy = cw = ch = 0;
        if (parentWidth < 16 || parentHeight < 16) return false;
        cw = Math.Clamp(Math.Max(8, width), 8, parentWidth);
        ch = Math.Clamp(Math.Max(16, height), 16, parentHeight);
        var limit = trayLeft > 24 ? Math.Min(parentWidth, trayLeft) : parentWidth;
        if (limit < 8) return false;
        if (cw > limit) cw = limit;
        cx = x;
        if (cx + cw > limit) cx = limit - cw;
        if (cx < 0) cx = 0;
        if (cx + cw > parentWidth) cw = Math.Max(8, parentWidth - cx);
        cy = y < 0 ? 0 : y;
        if (cy + ch > parentHeight) cy = Math.Max(0, parentHeight - ch);
        if (cy + ch > parentHeight) ch = Math.Max(16, parentHeight - cy);
        return cw >= 8 && ch >= 16 && cx + cw <= parentWidth;
    }

    private void RememberBasis(MetricsBarForm form, int physW, int physH)
    {
        var clientW = Math.Max(1, form.ClientSize.Width);
        var clientH = Math.Max(1, form.ClientSize.Height);
        // ClientSize can still be the previous frame (or 1px) when this runs.
        // Learning a scale from that makes the next placement larger, forever.
        if (clientW <= 8 || clientH <= 8) return;
        var ratioW = physW / (double)clientW;
        var ratioH = physH / (double)clientH;
        if (ratioW is < 0.5 or > 3 || ratioH is < 0.5 or > 3) return;
        _basisPhysW = physW;
        _basisPhysH = physH;
        _basisClientW = clientW;
        _basisClientH = clientH;
        _basisParent = _hTaskbar;
    }

    private void ResetPlacementBasis()
    {
        _hasPlaced = false;
        _basisClientW = _basisClientH = 0;
        _basisPhysW = _basisPhysH = 0;
        _lastX = int.MinValue;
        _basisParent = _hTaskbar;
    }

    private static int ToPhysical(int wantClient, int basisClient, int basisPhys)
    {
        if (basisClient > 8 && basisPhys > 8)
        {
            var ratio = basisPhys / (double)basisClient;
            if (ratio is >= 0.5 and <= 3)
                return Math.Max(1, (int)Math.Round(wantClient * ratio));
        }
        return Math.Max(1, wantClient);
    }

    private bool TryClientOrigin(int physW, out int x, out int y)
    {
        var dpi = Math.Max(96, GetTaskbarDpi());
        var gap = Math.Max(4, dpi * 6 / 96);
        if (_hTray != 0
            && TaskbarNative.GetWindowRect(_hTray, out var tr)
            && TaskbarNative.GetWindowRect(_hTaskbar, out var parent))
        {
            x = tr.left - physW - gap - parent.left;
            y = Math.Max(0, _taskbarRect.Top - parent.top);
            return true;
        }

        if (TaskbarNative.GetWindowRect(_hTaskbar, out var taskbar))
        {
            x = taskbar.right - taskbar.left - physW - Math.Max(gap, dpi * 90 / 96);
            y = Math.Max(0, _taskbarRect.Top - taskbar.top);
            return true;
        }

        x = y = 0;
        return false;
    }

    public void Detach(MetricsBarForm form)
    {
        if (!form.IsHandleCreated) return;
        if (_hTaskbar != 0 && TaskbarNative.IsWindow(_hTaskbar) && TaskbarNative.IsHungAppWindow(_hTaskbar))
            return;
        TaskbarNative.SetParent(form.Handle, 0);
    }

    private static int GetTaskbarDpi()
    {
        var tb = TaskbarNative.FindWindow("Shell_TrayWnd", null);
        if (tb == 0) return 96;
        try { return (int)TaskbarNative.GetDpiForWindow(tb); }
        catch { return 96; }
    }

    public bool IsLightTheme => _light;
}
