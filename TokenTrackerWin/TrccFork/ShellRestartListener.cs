using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TokenTrackerWin.TrccFork;

/// <summary>
/// Explorer broadcasts <c>TaskbarCreated</c> when it restarts. A NotifyIcon and a
/// window parented to the old taskbar do not survive that; without this the tray
/// icon is gone and the metrics child can take the new taskbar with it.
/// </summary>
internal sealed class ShellRestartListener : NativeWindow, IDisposable
{
    private readonly int _message;
    private readonly Action _restarted;

    public ShellRestartListener(Action restarted)
    {
        _restarted = restarted;
        _message = unchecked((int)RegisterWindowMessage("TaskbarCreated"));
        var cp = new CreateParams
        {
            Caption = "TokenTracker.ShellRestart",
            Style = 0,
            ExStyle = 0x00000080, // WS_EX_TOOLWINDOW: hidden from Alt+Tab
        };
        CreateHandle(cp);
    }

    protected override void WndProc(ref Message m)
    {
        if (_message != 0 && m.Msg == _message)
        {
            try { _restarted(); }
            catch (Exception ex) { Diag.Log("program", $"taskbar recreate failed: {ex.Message}"); }
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Handle != 0) DestroyHandle();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);
}
