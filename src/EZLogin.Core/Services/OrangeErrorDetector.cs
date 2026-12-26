using System.Security.Cryptography;
using System.Text;
using EZLogin.Core.Abstractions;
using EZLogin.Core.Models;

namespace EZLogin.Core.Services;

public static class OrangeErrorDetector
{
    private static readonly string[] ErrorPhrases =
    [
        "password entry has failed",
        "password entry",
        "failed",
        "invalid id",
        "incorrect",
        "wrong password",
        "blocked",
        "banned",
        "already connected",
        "cannot connect",
        "error"
    ];

    public static OrangeErrorResult DetectVisual(ScreenFrame? frame)
    {
        if (frame is null || frame.Width < 160 || frame.Height < 120)
        {
            return OrangeErrorResult.None;
        }

        int w = frame.Width;
        int h = frame.Height;
        int blackBarTop = FindBlackBarTop(frame);

        int y0 = Math.Min(h - 1, blackBarTop);
        int y1 = h - 2;
        int x1 = (int)(w * 0.65);

        int orangeCount = 0;
        int minX = int.MaxValue;
        int maxX = -1;
        int minY = int.MaxValue;
        int maxY = -1;
        var signatureCells = new HashSet<int>();

        for (int y = y0; y < y1; y++)
        {
            for (int x = 0; x < x1; x++)
            {
                if (!frame.TryGetPixel(x, y, out byte r, out byte g, out byte b) || !IsOrangeTextPixel(r, g, b))
                {
                    continue;
                }

                orangeCount++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;

                int qx = (x * 64) / w;
                int qy = (y * 128) / h;
                _ = signatureCells.Add((qy << 8) | qx);
            }
        }

        if (orangeCount < 16 || maxX < minX || maxY < minY)
        {
            return OrangeErrorResult.None;
        }

        int spanW = maxX - minX + 1;
        int spanH = maxY - minY + 1;
        int minSpanW = Math.Max(16, (int)(w * 0.012));
        int maxSpanH = Math.Max(36, (int)(h * 0.055));

        if (spanW < minSpanW || spanH < 4 || spanH > maxSpanH)
        {
            return OrangeErrorResult.None;
        }

        int[] probeRows =
        [
            Math.Max(y0, minY - 3),
            Math.Max(y0, minY - 2),
            Math.Min(y1 - 1, maxY + 2),
            Math.Min(y1 - 1, maxY + 3)
        ];

        int stepX = Math.Max(1, spanW / 40);
        int darkMarginCount = 0;
        int darkMarginTotal = 0;
        foreach (int checkY in probeRows)
        {
            for (int x = minX; x <= maxX; x += stepX)
            {
                if (!frame.TryGetPixel(x, checkY, out byte r, out byte g, out byte b))
                {
                    continue;
                }

                darkMarginTotal++;
                if (r < 28 && g < 28 && b < 28)
                {
                    darkMarginCount++;
                }
            }
        }

        double darkMarginRatio = darkMarginTotal == 0 ? 0.0 : (double)darkMarginCount / darkMarginTotal;
        if (darkMarginRatio < 0.80)
        {
            return OrangeErrorResult.None;
        }

        string signatureHash = ComputeSignatureHash(signatureCells, orangeCount);
        var box = new Rect2D(
            frame.Bounds.Left + minX,
            frame.Bounds.Top + minY,
            frame.Bounds.Left + maxX + 1,
            frame.Bounds.Top + maxY + 1);

        return new OrangeErrorResult(
            Detected: true,
            PixelCount: orangeCount,
            BoundingBox: box,
            DarkMarginRatio: darkMarginRatio,
            SignatureHash: signatureHash,
            RecognizedText: null,
            Reason: $"Orange status message detected ({orangeCount} px)");
    }

    public static OrangeErrorResult DetectWithOcr(ScreenFrame? frame, ITextOcrService? ocrService, bool forceOcr = false)
    {
        OrangeErrorResult visual = DetectVisual(frame);
        if (frame is null || ocrService is null || !ocrService.IsAvailable)
        {
            return visual;
        }

        if (!visual.Detected && !forceOcr)
        {
            return visual;
        }

        int blackBarTop = FindBlackBarTop(frame);
        int stripW = Math.Max(1, (int)(frame.Width * 0.60));
        int stripH = Math.Min(frame.Height, blackBarTop + Math.Max(48, (int)(frame.Height * 0.09))) - blackBarTop;
        if (stripH < 8)
        {
            return visual;
        }

        ScreenFrame strip = frame.Crop(0, blackBarTop, stripW, stripH).UpscaleNearest(3);
        string? text = ocrService.RecognizeText(strip, timeoutMs: 300);
        if (string.IsNullOrWhiteSpace(text))
        {
            return visual;
        }

        if (visual.Detected)
        {
            return visual with
            {
                RecognizedText = text,
                Reason = $"Orange message: {text}"
            };
        }

        if (ContainsErrorPhrase(text))
        {
            string hash = ComputeTextHash(text);
            var stripBox = new Rect2D(
                frame.Bounds.Left,
                frame.Bounds.Top + blackBarTop,
                frame.Bounds.Left + stripW,
                frame.Bounds.Top + blackBarTop + stripH);

            return new OrangeErrorResult(
                Detected: true,
                PixelCount: 0,
                BoundingBox: stripBox,
                DarkMarginRatio: 1.0,
                SignatureHash: hash,
                RecognizedText: text,
                Reason: $"Error text detected (OCR): {text}");
        }

        return visual;
    }

    public static bool ContainsErrorPhrase(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string normalized = text.Replace("file integrity check complete", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        if (normalized.Length == 0)
        {
            return false;
        }

        foreach (string phrase in ErrorPhrases)
        {
            if (normalized.Contains(phrase, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static int FindBlackBarTop(ScreenFrame frame)
    {
        int w = frame.Width;
        int h = frame.Height;
        int fallback = (int)(h * 0.875);

        int yStart = (int)(h * 0.93);
        int yEnd = (int)(h * 0.74);
        int darkStepX = Math.Max(1, w / 80);
        int divStepX = Math.Max(1, w / 100);
        int probeOffset = Math.Max(4, (int)(h * 0.006));
        int barOffset = Math.Max(3, (int)(h * 0.004));

        for (int y = yStart; y > yEnd; y--)
        {
            int probeY = Math.Min(h - 1, y + probeOffset);
            int darkOk = 0;
            int darkTotal = 0;
            for (int sx = (int)(w * 0.02); sx < (int)(w * 0.42); sx += darkStepX)
            {
                if (!frame.TryGetPixel(sx, probeY, out byte r, out byte g, out byte b))
                {
                    continue;
                }

                darkTotal++;
                if (r < 20 && g < 20 && b < 20)
                {
                    darkOk++;
                }
            }

            if (darkTotal == 0 || (double)darkOk / darkTotal < 0.90)
            {
                continue;
            }

            int divHits = 0;
            int divTotal = 0;
            for (int sx = (int)(w * 0.05); sx < (int)(w * 0.95); sx += divStepX)
            {
                if (!frame.TryGetPixel(sx, y, out byte r, out byte g, out byte b))
                {
                    continue;
                }

                divTotal++;
                if (r >= 65 && g >= 50 && b <= r + 15)
                {
                    divHits++;
                }
            }

            if (divTotal > 0 && (double)divHits / divTotal >= 0.45)
            {
                return Math.Min(h - 1, y + barOffset);
            }
        }

        return fallback;
    }

    private static bool IsOrangeTextPixel(byte r, byte g, byte b)
    {
        return r >= 90 && g >= 20 && (r - g) >= 22 && (r - b) >= 48 && g <= (r * 80) / 100;
    }

    private static string ComputeSignatureHash(HashSet<int> cells, int pixelCount)
    {
        var sorted = new List<int>(cells);
        sorted.Sort();

        var sb = new StringBuilder();
        sb.Append("count_bucket=").Append(pixelCount / 16).Append(';');
        foreach (int cell in sorted)
        {
            sb.Append(cell).Append(',');
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash)[..16];
    }

    private static string ComputeTextHash(string text)
    {
        string normalized = text.Trim().ToUpperInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes("OCR:" + normalized));
        return Convert.ToHexString(hash)[..16];
    }
}
