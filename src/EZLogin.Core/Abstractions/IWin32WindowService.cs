using EZLogin.Core.Models;

namespace EZLogin.Core.Abstractions;

public interface IWin32WindowService
{
    IntPtr GetForegroundWindowHandle();

    bool TryGetWindowClientBounds(IntPtr hwnd, out Rect2D bounds);

    bool TryGetForegroundWindowBounds(out Rect2D bounds);

    bool IsForegroundWindowCurrentProcess();

    bool IsWindowLikelyGame(
        IntPtr hwnd,
        IReadOnlyList<string> titleKeywords,
        IReadOnlyList<string> processNames,
        bool allowAnyNonShellFallback);

    bool TryFindGameWindow(
        IReadOnlyList<string> titleKeywords,
        IReadOnlyList<string> processNames,
        IntPtr preferredHwnd,
        out IntPtr hwnd,
        out string title);

    bool TryFocusWindow(IntPtr hwnd);

    void EnsureTopMostNoActivate(IntPtr hwnd);

    Rect2D GetVirtualScreenBounds();

    bool IsCurrentProcessElevated();

    void EnablePerMonitorDpiAwareness();
}
