using EZLogin.Core.Models;

namespace EZLogin.Core.Abstractions;

public interface IWin32InputService
{
    void MoveMouse(Point2D targetScreenPoint);

    void LeftClick(Point2D targetScreenPoint);

    void ClearTextField(IntPtr targetHwnd, Func<bool>? shouldAbort = null);

    void TypeText(IntPtr targetHwnd, string text, int keyDelayMs, Func<bool>? shouldAbort = null);

    void PressTab();

    void PressEscape();

    void PressEnter();

    bool IsEscapeKeyDown();
}
