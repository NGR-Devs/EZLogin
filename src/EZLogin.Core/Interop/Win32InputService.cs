using System.Runtime.InteropServices;
using EZLogin.Core.Abstractions;
using EZLogin.Core.Models;

namespace EZLogin.Core.Interop;

public sealed class Win32InputService : IWin32InputService
{
    private readonly IWin32WindowService _windowService;

    public Win32InputService(IWin32WindowService windowService)
    {
        _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
    }

    public void MoveMouse(Point2D targetScreenPoint)
    {
        Rect2D virtualBounds = _windowService.GetVirtualScreenBounds();
        int widthDenom = Math.Max(1, virtualBounds.Width - 1);
        int heightDenom = Math.Max(1, virtualBounds.Height - 1);

        int normalizedX = Math.Clamp(
            (int)Math.Round(((targetScreenPoint.X - virtualBounds.Left) * 65535.0) / widthDenom),
            0,
            65535);

        int normalizedY = Math.Clamp(
            (int)Math.Round(((targetScreenPoint.Y - virtualBounds.Top) * 65535.0) / heightDenom),
            0,
            65535);

        uint flags = NativeMethods.MOUSEEVENTF_MOVE
            | NativeMethods.MOUSEEVENTF_ABSOLUTE
            | NativeMethods.MOUSEEVENTF_VIRTUALDESK;

        SendMouseInput(normalizedX, normalizedY, flags);
    }

    public void LeftClick(Point2D targetScreenPoint)
    {
        MoveMouse(targetScreenPoint);
        Thread.Sleep(25);
        SendMouseInput(0, 0, NativeMethods.MOUSEEVENTF_LEFTDOWN);
        Thread.Sleep(30);
        SendMouseInput(0, 0, NativeMethods.MOUSEEVENTF_LEFTUP);
        Thread.Sleep(40);
    }

    public void ClearTextField(IntPtr targetHwnd, Func<bool>? shouldAbort = null)
    {
        if (shouldAbort?.Invoke() == true)
        {
            return;
        }

        IntPtr hkl = ResolveTargetKeyboardLayout(targetHwnd);

        // Try Ctrl+A + Backspace first for clients that support standard selection.
        try
        {
            SendVkKey(NativeMethods.VK_CONTROL, hkl, keyUp: false);
            Thread.Sleep(10);
            SendVkKey(NativeMethods.VK_A, hkl, keyUp: false);
            Thread.Sleep(15);
            SendVkKey(NativeMethods.VK_A, hkl, keyUp: true);
        }
        finally
        {
            SendVkKey(NativeMethods.VK_CONTROL, hkl, keyUp: true);
        }

        Thread.Sleep(12);
        TapVkKey(NativeMethods.VK_BACK, hkl, 12);
        Thread.Sleep(12);

        if (shouldAbort?.Invoke() == true)
        {
            return;
        }

        // Move to end and clear robustly with Backspace in case Silkroad ignores Ctrl+A.
        TapVkKey(NativeMethods.VK_END, hkl, 10);
        for (int i = 0; i < 28; i++)
        {
            if (shouldAbort?.Invoke() == true)
            {
                return;
            }

            TapVkKey(NativeMethods.VK_BACK, hkl, 4);
            Thread.Sleep(4);
        }
    }

    public void TypeText(IntPtr targetHwnd, string text, int keyDelayMs, Func<bool>? shouldAbort = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        int delay = Math.Clamp(keyDelayMs, 5, 150);
        IntPtr hkl = ResolveTargetKeyboardLayout(targetHwnd);
        bool capsLockOn = (NativeMethods.GetKeyState(NativeMethods.VK_CAPITAL) & 0x0001) != 0;

        foreach (char ch in text)
        {
            if (shouldAbort?.Invoke() == true)
            {
                return;
            }

            short vkScan = NativeMethods.VkKeyScanEx(ch, hkl);
            if (vkScan == -1)
            {
                SendUnicodeChar(ch);
                Thread.Sleep(delay);
                continue;
            }

            byte vk = (byte)(vkScan & 0xFF);
            byte shiftState = (byte)((vkScan >> 8) & 0xFF);
            bool needShift = ResolveCharShift(ch, (shiftState & 0x01) != 0, capsLockOn);
            bool needCtrl = (shiftState & 0x02) != 0;
            bool needAlt = (shiftState & 0x04) != 0;

            bool shiftDown = false;
            bool ctrlDown = false;
            bool altDown = false;

            try
            {
                if (needCtrl)
                {
                    SendVkKey(NativeMethods.VK_CONTROL, hkl, keyUp: false);
                    ctrlDown = true;
                }

                if (needAlt)
                {
                    SendVkKey(NativeMethods.VK_MENU, hkl, keyUp: false);
                    altDown = true;
                }

                if (needShift)
                {
                    SendVkKey(NativeMethods.VK_SHIFT, hkl, keyUp: false);
                    shiftDown = true;
                }

                if (shiftDown || ctrlDown || altDown)
                {
                    Thread.Sleep(6);
                }

                SendVkKey(vk, hkl, keyUp: false);
                Thread.Sleep(Math.Max(6, delay / 2));
                SendVkKey(vk, hkl, keyUp: true);
            }
            finally
            {
                if (shiftDown)
                {
                    SendVkKey(NativeMethods.VK_SHIFT, hkl, keyUp: true);
                }

                if (altDown)
                {
                    SendVkKey(NativeMethods.VK_MENU, hkl, keyUp: true);
                }

                if (ctrlDown)
                {
                    SendVkKey(NativeMethods.VK_CONTROL, hkl, keyUp: true);
                }
            }

            Thread.Sleep(delay);
        }
    }

    public void PressTab()
    {
        SendScanAndVk(NativeMethods.VK_TAB, scanCode: 0x0F, keyUp: false, extended: false);
        Thread.Sleep(30);
        SendScanAndVk(NativeMethods.VK_TAB, scanCode: 0x0F, keyUp: true, extended: false);
    }

    public void PressEscape()
    {
        SendScanAndVk(NativeMethods.VK_ESCAPE, scanCode: 0x01, keyUp: false, extended: false);
        Thread.Sleep(30);
        SendScanAndVk(NativeMethods.VK_ESCAPE, scanCode: 0x01, keyUp: true, extended: false);
    }

    public void PressEnter()
    {
        SendScanAndVk(NativeMethods.VK_RETURN, scanCode: 0x1C, keyUp: false, extended: false);
        Thread.Sleep(35);
        SendScanAndVk(NativeMethods.VK_RETURN, scanCode: 0x1C, keyUp: true, extended: false);
    }

    public bool IsEscapeKeyDown()
    {
        return (NativeMethods.GetAsyncKeyState(NativeMethods.VK_ESCAPE) & 0x8000) != 0;
    }

    public static bool ResolveCharShift(char ch, bool requiresShiftFromVk, bool capsLockOn)
    {
        return char.IsLetter(ch) ? requiresShiftFromVk ^ capsLockOn : requiresShiftFromVk;
    }

    private static IntPtr ResolveTargetKeyboardLayout(IntPtr targetHwnd)
    {
        if (targetHwnd != IntPtr.Zero)
        {
            uint threadId = NativeMethods.GetWindowThreadProcessId(targetHwnd, out _);
            if (threadId != 0)
            {
                IntPtr targetHkl = NativeMethods.GetKeyboardLayout(threadId);
                if (targetHkl != IntPtr.Zero)
                {
                    return targetHkl;
                }
            }
        }

        return NativeMethods.GetKeyboardLayout(0);
    }

    private static void TapVkKey(int vk, IntPtr hkl, int holdMs)
    {
        SendVkKey(vk, hkl, keyUp: false);
        Thread.Sleep(holdMs);
        SendVkKey(vk, hkl, keyUp: true);
    }

    private static void SendVkKey(int vk, IntPtr hkl, bool keyUp)
    {
        uint scanCode = NativeMethods.MapVirtualKeyEx((uint)vk, NativeMethods.MAPVK_VK_TO_VSC, hkl);
        bool extended = IsExtendedVirtualKey(vk);
        SendScanAndVk(vk, scanCode, keyUp, extended);
    }

    private static void SendScanAndVk(int vk, uint scanCode, bool keyUp, bool extended)
    {
        uint flags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0;
        if (extended)
        {
            flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
        }

        INPUT[] inputs =
        [
            new INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = (ushort)vk,
                        wScan = (ushort)scanCode,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = UIntPtr.Zero
                    }
                }
            }
        ];

        _ = NativeMethods.SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void SendUnicodeChar(char ch)
    {
        INPUT[] inputs =
        [
            new INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = ch,
                        dwFlags = NativeMethods.KEYEVENTF_UNICODE,
                        time = 0,
                        dwExtraInfo = UIntPtr.Zero
                    }
                }
            },
            new INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = ch,
                        dwFlags = NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP,
                        time = 0,
                        dwExtraInfo = UIntPtr.Zero
                    }
                }
            }
        ];

        _ = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void SendMouseInput(int dx, int dy, uint flags)
    {
        INPUT[] inputs =
        [
            new INPUT
            {
                type = NativeMethods.INPUT_MOUSE,
                U = new INPUTUNION
                {
                    mi = new MOUSEINPUT
                    {
                        dx = dx,
                        dy = dy,
                        mouseData = 0,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = UIntPtr.Zero
                    }
                }
            }
        ];

        _ = NativeMethods.SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    private static bool IsExtendedVirtualKey(int virtualKey)
    {
        return (virtualKey >= 0x21 && virtualKey <= 0x28)
            || virtualKey == 0x2D
            || virtualKey == 0x2E
            || virtualKey == 0xA3
            || virtualKey == 0xA5;
    }
}
