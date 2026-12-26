using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using EZLogin.Core.Abstractions;
using EZLogin.Core.Models;

namespace EZLogin.Core.Interop;

public sealed class Win32WindowService : IWin32WindowService
{
    private const int MinGameWidth = 640;
    private const int MinGameHeight = 400;

    private static readonly HashSet<string> ShellWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "CabinetWClass",
        "Chrome_WidgetWin_1",
        "MozillaWindowClass",
        "ApplicationFrameWindow",
        "TaskManagerWindow",
        "Notepad",
        "ConsoleWindowClass",
        "CASCADIA_HOSTING_WINDOW_CLASS"
    };

    public IntPtr GetForegroundWindowHandle()
    {
        return NativeMethods.GetForegroundWindow();
    }

    public bool TryGetWindowClientBounds(IntPtr hwnd, out Rect2D bounds)
    {
        bounds = default;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        if (NativeMethods.GetClientRect(hwnd, out RECT clientRect))
        {
            int width = clientRect.Right - clientRect.Left;
            int height = clientRect.Bottom - clientRect.Top;
            if (width > 0 && height > 0)
            {
                var topLeft = new POINT { X = clientRect.Left, Y = clientRect.Top };
                if (NativeMethods.ClientToScreen(hwnd, ref topLeft))
                {
                    bounds = new Rect2D(topLeft.X, topLeft.Y, topLeft.X + width, topLeft.Y + height);
                    if (bounds.IsValid)
                    {
                        return true;
                    }
                }
            }
        }

        if (NativeMethods.GetWindowRect(hwnd, out RECT windowRect))
        {
            bounds = new Rect2D(windowRect.Left, windowRect.Top, windowRect.Right, windowRect.Bottom);
            return bounds.IsValid;
        }

        return false;
    }

    public bool TryGetForegroundWindowBounds(out Rect2D bounds)
    {
        return TryGetWindowClientBounds(NativeMethods.GetForegroundWindow(), out bounds);
    }

    public bool IsForegroundWindowCurrentProcess()
    {
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid != 0 && pid == (uint)Environment.ProcessId;
    }

    public bool IsWindowLikelyGame(
        IntPtr hwnd,
        IReadOnlyList<string> titleKeywords,
        IReadOnlyList<string> processNames,
        bool allowAnyNonShellFallback)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
        {
            return false;
        }

        if (NativeMethods.IsIconic(hwnd))
        {
            return false;
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId)
        {
            return false;
        }

        string className = GetWindowClassName(hwnd);
        if (className.Length > 0 && ShellWindowClasses.Contains(className))
        {
            return false;
        }

        if (!TryGetWindowClientBounds(hwnd, out Rect2D bounds)
            || bounds.Width < MinGameWidth
            || bounds.Height < MinGameHeight)
        {
            return false;
        }

        string title = GetWindowTitle(hwnd);
        if (MatchesKeyword(title, titleKeywords))
        {
            return true;
        }

        string processName = TryGetProcessName(pid);
        if (MatchesProcessName(processName, processNames))
        {
            return true;
        }

        return allowAnyNonShellFallback;
    }

    public bool TryFindGameWindow(
        IReadOnlyList<string> titleKeywords,
        IReadOnlyList<string> processNames,
        IntPtr preferredHwnd,
        out IntPtr hwnd,
        out string title)
    {
        hwnd = IntPtr.Zero;
        title = string.Empty;

        if (preferredHwnd != IntPtr.Zero && IsExplicitGameMatch(preferredHwnd, titleKeywords, processNames))
        {
            hwnd = preferredHwnd;
            title = GetWindowTitle(preferredHwnd);
            return true;
        }

        IntPtr found = IntPtr.Zero;
        string foundTitle = string.Empty;

        _ = NativeMethods.EnumWindows((candidate, _) =>
        {
            if (IsExplicitGameMatch(candidate, titleKeywords, processNames))
            {
                found = candidate;
                foundTitle = GetWindowTitle(candidate);
                return false;
            }

            return true;
        }, IntPtr.Zero);

        if (found != IntPtr.Zero)
        {
            hwnd = found;
            title = foundTitle;
            return true;
        }

        return false;
    }

    public bool TryFocusWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        if (NativeMethods.IsIconic(hwnd))
        {
            _ = NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        IntPtr currentForeground = NativeMethods.GetForegroundWindow();
        if (currentForeground == hwnd)
        {
            return true;
        }

        uint currentThreadId = NativeMethods.GetCurrentThreadId();
        uint foregroundThreadId = currentForeground != IntPtr.Zero
            ? NativeMethods.GetWindowThreadProcessId(currentForeground, out _)
            : 0;

        bool attached = false;
        try
        {
            if (foregroundThreadId != 0 && foregroundThreadId != currentThreadId)
            {
                attached = NativeMethods.AttachThreadInput(currentThreadId, foregroundThreadId, true);
            }

            _ = NativeMethods.BringWindowToTop(hwnd);
            _ = NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                _ = NativeMethods.AttachThreadInput(currentThreadId, foregroundThreadId, false);
            }
        }

        return NativeMethods.GetForegroundWindow() == hwnd;
    }

    public void EnsureTopMostNoActivate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return;
        }

        _ = NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public Rect2D GetVirtualScreenBounds()
    {
        int left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

        if (width <= 0)
        {
            width = 1920;
        }

        if (height <= 0)
        {
            height = 1080;
        }

        return new Rect2D(left, top, left + width, top + height);
    }

    public bool IsCurrentProcessElevated()
    {
        IntPtr tokenHandle = IntPtr.Zero;
        try
        {
            if (!NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.TOKEN_QUERY,
                out tokenHandle))
            {
                return false;
            }

            if (NativeMethods.GetTokenInformation(
                tokenHandle,
                NativeMethods.TokenElevation,
                out TOKEN_ELEVATION elevation,
                Marshal.SizeOf<TOKEN_ELEVATION>(),
                out _))
            {
                return elevation.TokenIsElevated != 0;
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (tokenHandle != IntPtr.Zero)
            {
                _ = NativeMethods.CloseHandle(tokenHandle);
            }
        }
    }

    public void EnablePerMonitorDpiAwareness()
    {
        try
        {
            _ = NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
        catch
        {
            // Ignore on platforms or Windows builds without SetProcessDpiAwarenessContext.
        }
    }

    private bool IsExplicitGameMatch(IntPtr hwnd, IReadOnlyList<string> titleKeywords, IReadOnlyList<string> processNames)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
        {
            return false;
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId)
        {
            return false;
        }

        string className = GetWindowClassName(hwnd);
        if (className.Length > 0 && ShellWindowClasses.Contains(className))
        {
            return false;
        }

        if (!NativeMethods.IsIconic(hwnd))
        {
            if (!TryGetWindowClientBounds(hwnd, out Rect2D bounds)
                || bounds.Width < MinGameWidth
                || bounds.Height < MinGameHeight)
            {
                return false;
            }
        }

        string title = GetWindowTitle(hwnd);
        if (MatchesKeyword(title, titleKeywords))
        {
            return true;
        }

        string processName = TryGetProcessName(pid);
        return MatchesProcessName(processName, processNames);
    }

    private static bool MatchesKeyword(string title, IReadOnlyList<string> keywords)
    {
        if (string.IsNullOrWhiteSpace(title) || keywords.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < keywords.Count; i++)
        {
            string keyword = keywords[i];
            if (!string.IsNullOrWhiteSpace(keyword) && title.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesProcessName(string processName, IReadOnlyList<string> processNames)
    {
        if (string.IsNullOrWhiteSpace(processName) || processNames.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < processNames.Count; i++)
        {
            string candidate = processNames[i];
            if (!string.IsNullOrWhiteSpace(candidate)
                && processName.Equals(candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        int len = NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static string TryGetProcessName(uint pid)
    {
        try
        {
            using Process process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }
}
