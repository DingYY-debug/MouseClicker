using InputInterceptorNS;

namespace MouseClicker;

internal sealed class InterceptionMouseBackend : IDisposable
{
    private readonly object _sync = new();
    private MouseHook? _mouseHook;
    private bool _disposed;
    private bool _faulted;
    private string _status = "正在检测驱动…";

    internal event EventHandler? StatusChanged;

    internal bool IsAvailable => !_disposed && !_faulted && _mouseHook?.CanSimulateInput == true;
    internal string Status => _status;

    internal InterceptionMouseBackend()
    {
        Initialize();
    }

    private void Initialize()
    {
        try
        {
            if (!InputInterceptor.CheckDriverInstalled())
            {
                _status = "输入：Windows（未安装驱动）";
                return;
            }

            if (!InputInterceptor.Initialize())
            {
                _status = "输入：Windows（驱动需重启）";
                return;
            }

            var hook = new MouseHook(MouseFilter.None, null);
            if (!hook.CanSimulateInput)
            {
                hook.Dispose();
                _status = "输入：Windows（驱动未捕获鼠标）";
                return;
            }

            _mouseHook = hook;
            _status = "输入：Interception 驱动";
        }
        catch (Exception exception) when (
            exception is DllNotFoundException or
            BadImageFormatException or
            InvalidOperationException)
        {
            _status = "输入：Windows（驱动不可用）";
        }
    }

    internal bool TryMoveCursor(int x, int y)
    {
        lock (_sync)
        {
            if (!IsAvailable)
            {
                return false;
            }

            try
            {
                bool succeeded = _mouseHook!.SetCursorPosition(x, y, useWinAPI: false);
                if (!succeeded)
                {
                    MarkFaulted("输入：Windows（驱动移动失败）");
                }
                return succeeded;
            }
            catch
            {
                MarkFaulted("输入：Windows（驱动移动异常）");
                return false;
            }
        }
    }

    internal bool TryClick(MouseButtonKind button, int releaseDelay = 50)
    {
        lock (_sync)
        {
            if (!IsAvailable)
            {
                return false;
            }

            try
            {
                bool succeeded = button switch
                {
                    MouseButtonKind.Left => _mouseHook!.SimulateLeftButtonClick(releaseDelay),
                    MouseButtonKind.Right => _mouseHook!.SimulateRightButtonClick(releaseDelay),
                    MouseButtonKind.Middle => _mouseHook!.SimulateMiddleButtonClick(releaseDelay),
                    _ => false
                };

                if (!succeeded)
                {
                    MarkFaulted("输入：Windows（驱动点击失败）");
                }
                return succeeded;
            }
            catch
            {
                MarkFaulted("输入：Windows（驱动点击异常）");
                return false;
            }
        }
    }

    private void MarkFaulted(string status)
    {
        _faulted = true;
        _status = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _mouseHook?.Dispose();
            _mouseHook = null;
            InputInterceptor.Dispose();
        }
    }
}
