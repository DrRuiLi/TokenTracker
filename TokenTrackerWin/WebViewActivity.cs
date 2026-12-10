namespace TokenTrackerWin;

/// <summary>Sleep hidden renderers, retaining the document and its login state.</summary>
internal sealed class WebViewActivity : IDisposable
{
    private readonly Action<bool> _setVisible;
    private readonly Action _resume;
    private readonly Func<Task<bool>> _suspend;
    private readonly Action<string> _log;
    private bool _shouldRun;
    private int _epoch;
    private Task? _suspensionTask;
    private bool _disposed;

    internal Task WhenSettled => _suspensionTask ?? Task.CompletedTask;

    public WebViewActivity(Action<bool> setVisible, Action resume,
        Func<Task<bool>> suspend, Action<string> log)
    {
        _setVisible = setVisible;
        _resume = resume;
        _suspend = suspend;
        _log = log;
    }

    public void Update(bool visible, bool keepRunning = false)
    {
        if (_disposed) return;
        var epoch = ++_epoch;
        _shouldRun = visible || keepRunning;
        try
        {
            _setVisible(visible);
            if (_shouldRun) _resume();
            else if (_suspensionTask is not { IsCompleted: false }) _suspensionTask = SuspendAsync(epoch);
        }
        catch (Exception ex) { _log($"webview activity update failed: {ex.Message}"); }
    }

    private async Task SuspendAsync(int epoch)
    {
        try
        {
            // Allow WPF's Visibility change to reach the composition controller.
            await Task.Yield();
            if (_disposed || epoch != _epoch || _shouldRun) return;
            var suspended = await _suspend();
            // Show() can win while TrySuspendAsync is still completing. A stale
            // suspend used to leave the page asleep inside a window the user
            // could not see and could not find on the taskbar.
            if (_disposed || epoch != _epoch || _shouldRun)
            {
                if (!_disposed && _shouldRun) Resume();
                return;
            }
            _log($"hidden webview suspended={suspended}");
        }
        catch (Exception ex)
        {
            if (!_disposed) _log($"webview suspend failed: {ex.Message}");
        }
        finally
        {
            if (!_disposed && _shouldRun) Resume();
        }
    }

    private void Resume()
    {
        try { _resume(); }
        catch (Exception ex) { _log($"webview resume failed: {ex.Message}"); }
    }

    public void Dispose() => _disposed = true;
}
