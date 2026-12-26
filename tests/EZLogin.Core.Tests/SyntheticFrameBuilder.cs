using EZLogin.Core.Models;

namespace EZLogin.Core.Tests;

internal static class SyntheticFrameBuilder
{
    public static ScreenFrame CreateFilled(int width, int height, byte r, byte g, byte b, int originX = 0, int originY = 0)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = 255;
        }

        return new ScreenFrame(new Rect2D(originX, originY, originX + width, originY + height), width, height, pixels);
    }

    public static void FillRect(ScreenFrame frame, int x0, int y0, int x1, int y1, byte r, byte g, byte b)
    {
        for (int y = Math.Max(0, y0); y <= Math.Min(frame.Height - 1, y1); y++)
        {
            for (int x = Math.Max(0, x0); x <= Math.Min(frame.Width - 1, x1); x++)
            {
                SetPixel(frame, x, y, r, g, b);
            }
        }
    }

    public static void DrawRectBorder(ScreenFrame frame, int x0, int y0, int x1, int y1, byte r, byte g, byte b)
    {
        for (int x = Math.Max(0, x0); x <= Math.Min(frame.Width - 1, x1); x++)
        {
            SetPixel(frame, x, y0, r, g, b);
            SetPixel(frame, x, y1, r, g, b);
        }

        for (int y = Math.Max(0, y0); y <= Math.Min(frame.Height - 1, y1); y++)
        {
            SetPixel(frame, x0, y, r, g, b);
            SetPixel(frame, x1, y, r, g, b);
        }
    }

    public static void SetPixel(ScreenFrame frame, int x, int y, byte r, byte g, byte b)
    {
        if (x < 0 || x >= frame.Width || y < 0 || y >= frame.Height)
        {
            return;
        }

        int idx = ((y * frame.Width) + x) * 4;
        frame.BgraPixels[idx] = b;
        frame.BgraPixels[idx + 1] = g;
        frame.BgraPixels[idx + 2] = r;
        frame.BgraPixels[idx + 3] = 255;
    }

    public static ScreenFrame CreateSyntheticLoginFrame(
        int width = 1280,
        int height = 720,
        int originX = 0,
        int originY = 0,
        bool includeFilledText = false,
        bool includeOrangeError = false,
        bool includeGreenText = false,
        bool includeOrangeAboveDivider = false,
        bool caretInId = false,
        bool caretInPw = false)
    {
        // Warm bright sky/city background
        ScreenFrame frame = CreateFilled(width, height, 150, 125, 95, originX, originY);

        // Bottom gold divider + black status bar
        int dividerY = (int)(height * 0.87);
        FillRect(frame, 0, dividerY, width - 1, dividerY + 1, 145, 130, 95);
        FillRect(frame, 0, dividerY + 2, width - 1, height - 1, 0, 0, 0);

        // Login dialog outer dark panel
        int boxW = Math.Max(92, (int)(width * 0.074));
        int boxH = Math.Max(14, (int)(height * 0.02));
        int gap = Math.Max(4, (int)(height * 0.006));
        int boxX0 = (int)(width * 0.48);
        int boxX1 = boxX0 + boxW;
        int idY0 = (int)(height * 0.535);
        int idY1 = idY0 + boxH;
        int pwY0 = idY1 + gap;
        int pwY1 = pwY0 + boxH;
        int srvY0 = pwY1 + gap;
        int srvY1 = srvY0 + boxH;

        FillRect(frame, boxX0 - (int)(boxW * 0.68), idY0 - 16, boxX1 + 16, srvY1 + 16, 12, 10, 8);
        DrawRectBorder(frame, boxX0 - (int)(boxW * 0.68), idY0 - 16, boxX1 + 16, srvY1 + 16, 175, 150, 105);

        // ID & PW & Server boxes
        FillRect(frame, boxX0 + 1, idY0 + 1, boxX1 - 1, idY1 - 1, 2, 2, 2);
        DrawRectBorder(frame, boxX0, idY0, boxX1, idY1, 175, 162, 130);

        FillRect(frame, boxX0 + 1, pwY0 + 1, boxX1 - 1, pwY1 - 1, 2, 2, 2);
        DrawRectBorder(frame, boxX0, pwY0, boxX1, pwY1, 175, 162, 130);

        FillRect(frame, boxX0 + 1, srvY0 + 1, boxX0 + (int)(boxW * 0.62), srvY1 - 1, 4, 4, 4);
        DrawRectBorder(frame, boxX0, srvY0, boxX0 + (int)(boxW * 0.62), srvY1, 165, 152, 120);

        if (includeFilledText)
        {
            FillRect(frame, boxX0 + (boxW / 2) - 10, idY0 + 4, boxX0 + (boxW / 2) + 10, idY1 - 4, 210, 200, 185);
            FillRect(frame, boxX0 + (boxW / 2) - 6, pwY0 + 4, boxX0 + (boxW / 2) + 6, pwY1 - 4, 210, 200, 185);
        }

        if (includeGreenText)
        {
            int gy0 = dividerY + 12;
            for (int x = 10; x < 160; x += 2)
            {
                FillRect(frame, x, gy0, x, gy0 + 7, 15, 175, 30);
            }
        }

        if (includeOrangeError)
        {
            int oy0 = dividerY + 12;
            for (int x = 10; x < 210; x += 3)
            {
                FillRect(frame, x, oy0, x + 1, oy0 + 7, 195, 105, 55);
            }
        }

        if (includeOrangeAboveDivider)
        {
            FillRect(frame, 40, dividerY - 90, 260, dividerY - 30, 210, 110, 45);
        }

        if (caretInId)
        {
            int cx = boxX0 + (boxW / 2);
            FillRect(frame, cx, idY0 + 3, cx + 1, idY1 - 3, 250, 250, 250);
        }

        if (caretInPw)
        {
            int cx = boxX0 + (boxW / 2);
            FillRect(frame, cx, pwY0 + 3, cx + 1, pwY1 - 3, 250, 250, 250);
        }

        return frame;
    }
}
