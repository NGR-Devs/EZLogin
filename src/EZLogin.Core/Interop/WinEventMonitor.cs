namespace EZLogin.Core.Interop;

public sealed class WinEventMonitor : IDisposable
{
    private readonly object _syncRoot = new();
    private readonly ManualResetEventSlim _started = new(false);
    private Thread? _pumpThread;
    private uint _pumpThreadId;
    private IntPtr _fgHook;
    private NativeMethods.WinEventDelegate? _callback;
    private bool _disposed;

    public event EventHandler<IntPtr>? ForegroundChanged;

    public bool IsActive
    {
        get
        {
            lock (_syncRoot)
            {
                return _fgHook != IntPtr.Zero;
            }
        }
    }

    public bool Start()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        lock (_syncRoot)
        {
            if (_disposed || _pumpThread is not null)
            {
                return IsActive;
            }

            _pumpThread = new Thread(PumpLoop)
            {
                IsBackground = true,
                Name = "EZLogin.WinEventMonitor"
            };
            _pumpThread.Start();
        }

        _started.Wait(TimeSpan.FromMilliseconds(500));
        return IsActive;
    }

    private void PumpLoop()
    {
        try
        {
            _pumpThreadId = NativeMethods.GetCurrentThreadId();
            _callback = OnWinEvent;
            uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;

            lock (_syncRoot)
            {
                if (_disposed)
                {
                    return;
                }

                _fgHook = NativeMethods.SetWinEventHook(
                    NativeMethods.EVENT_SYSTEM_FOREGROUND,
                    NativeMethods.EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero,
                    _callback,
                    0,
                    0,
                    flags);
            }

            _started.Set();

            while (NativeMethods.GetMessage(out NativeMethods.MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                _ = NativeMethods.TranslateMessage(ref msg);
                _ = NativeMethods.DispatchMessage(ref msg);
            }
        }
        catch
        {
            // Ignore unexpected Win32 errors on restricted desktops or shutdown.
        }
        finally
        {
            _started.Set();
            lock (_syncRoot)
            {
                if (_fgHook != IntPtr.Zero)
                {
                    _ = NativeMethods.UnhookWinEvent(_fgHook);
                    _fgHook = IntPtr.Zero;
                }
            }
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (hwnd != IntPtr.Zero && eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
        {
            ForegroundChanged?.Invoke(this, hwnd);
        }
    }

    public void Dispose()
    {
        uint threadId;
        Thread? thread;
        lock (_syncRoot)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            threadId = _pumpThreadId;
            thread = _pumpThread;
        }

        if (threadId != 0 && OperatingSystem.IsWindows())
        {
            _ = NativeMethods.PostThreadMessage(threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }

        thread?.Join(TimeSpan.FromMilliseconds(350));
        _started.Dispose();
    }
}
