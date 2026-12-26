using EZLogin.Core.Models;

namespace EZLogin.Core.Services;

public static class LoginScreenDetector
{
    private readonly record struct HRun(int Y, int X0, int X1);

    private readonly record struct CandidateBox(int X0, int Y0, int X1, int Y1, double DarkRatio, double VerticalRatio);

    public static LoginDetectionResult Detect(ScreenFrame? frame)
    {
        if (frame is null || frame.Width < 320 || frame.Height < 200 || frame.IsMostlyBlack())
        {
            return LoginDetectionResult.NotDetected;
        }

        int w = frame.Width;
        int h = frame.Height;

        int sx0 = (int)(w * 0.25);
        int sx1 = (int)(w * 0.75);
        int sy0 = (int)(h * 0.30);
        int sy1 = (int)(h * 0.80);

        int minBoxW = Math.Max(50, (int)(w * 0.032));
        int maxBoxW = (int)(w * 0.24);
        int minBoxH = Math.Max(10, (int)(h * 0.008));
        int maxBoxH = Math.Max(24, (int)(h * 0.048));

        var rawRuns = new List<HRun>();
        for (int y = sy0; y < sy1; y++)
        {
            int runStart = -1;
            int gap = 0;

            for (int x = sx0; x < sx1; x++)
            {
                if (frame.TryGetPixel(x, y, out byte r, out byte g, out byte b) && IsBorderPixel(r, g, b))
                {
                    if (runStart < 0)
                    {
                        runStart = x;
                    }

                    gap = 0;
                }
                else if (runStart >= 0)
                {
                    gap++;
                    if (gap > 3)
                    {
                        int endX = x - gap;
                        int length = endX - runStart + 1;
                        if (length >= minBoxW && length <= maxBoxW)
                        {
                            rawRuns.Add(new HRun(y, runStart, endX));
                        }

                        runStart = -1;
                        gap = 0;
                    }
                }
            }

            if (runStart >= 0)
            {
                int endX = sx1 - 1 - gap;
                int length = endX - runStart + 1;
                if (length >= minBoxW && length <= maxBoxW)
                {
                    rawRuns.Add(new HRun(y, runStart, endX));
                }
            }
        }

        if (rawRuns.Count < 4)
        {
            return LoginDetectionResult.NotDetected;
        }

        var mergedRuns = new List<HRun>(rawRuns.Count);
        foreach (HRun run in rawRuns)
        {
            if (mergedRuns.Count > 0)
            {
                HRun prev = mergedRuns[^1];
                if (run.Y - prev.Y <= 2 && Math.Abs(run.X0 - prev.X0) <= 5 && Math.Abs(run.X1 - prev.X1) <= 5)
                {
                    mergedRuns[^1] = new HRun(
                        (prev.Y + run.Y) / 2,
                        Math.Min(prev.X0, run.X0),
                        Math.Max(prev.X1, run.X1));
                    continue;
                }
            }

            mergedRuns.Add(run);
        }

        var candidates = new List<CandidateBox>();
        for (int i = 0; i < mergedRuns.Count; i++)
        {
            HRun top = mergedRuns[i];
            for (int j = i + 1; j < mergedRuns.Count; j++)
            {
                HRun bot = mergedRuns[j];
                int dy = bot.Y - top.Y;
                if (dy < minBoxH)
                {
                    continue;
                }

                if (dy > maxBoxH)
                {
                    break;
                }

                if (Math.Abs(top.X0 - bot.X0) > 5 || Math.Abs(top.X1 - bot.X1) > 5)
                {
                    continue;
                }

                int bx0 = (top.X0 + bot.X0) / 2;
                int bx1 = (top.X1 + bot.X1) / 2;
                int bw = bx1 - bx0 + 1;
                double aspect = (double)bw / dy;
                if (aspect < 3.0 || aspect > 12.0)
                {
                    continue;
                }

                int iy0 = Math.Min(bot.Y - 1, top.Y + Math.Max(2, dy / 5));
                int iy1 = Math.Max(iy0, bot.Y - Math.Max(2, dy / 5));
                int ix0 = Math.Min(bx1 - 1, bx0 + Math.Max(3, bw / 25));
                int ix1 = Math.Max(ix0, bx1 - Math.Max(3, bw / 25));

                int stepY = Math.Max(1, (iy1 - iy0) / 4);
                int stepX = Math.Max(1, (ix1 - ix0) / 16);
                int darkCount = 0;
                int totalCount = 0;
                long interiorLumSum = 0;

                for (int sy = iy0; sy <= iy1; sy += stepY)
                {
                    for (int sx = ix0; sx <= ix1; sx += stepX)
                    {
                        if (!frame.TryGetPixel(sx, sy, out byte r, out byte g, out byte b))
                        {
                            continue;
                        }

                        totalCount++;
                        interiorLumSum += (r + g + b) / 3;
                        if (IsDarkPixel(r, g, b))
                        {
                            darkCount++;
                        }
                    }
                }

                if (totalCount == 0)
                {
                    continue;
                }

                double darkRatio = (double)darkCount / totalCount;
                if (darkRatio < 0.70)
                {
                    continue;
                }

                double interiorMeanLum = (double)interiorLumSum / totalCount;

                int borderStep = Math.Max(1, bw / 20);
                long borderLumSum = 0;
                int borderCount = 0;
                for (int sx = bx0 + 2; sx <= bx1 - 1; sx += borderStep)
                {
                    if (frame.TryGetPixel(sx, top.Y, out byte tr, out byte tg, out byte tb))
                    {
                        borderLumSum += (tr + tg + tb) / 3;
                        borderCount++;
                    }

                    if (frame.TryGetPixel(sx, bot.Y, out byte br, out byte bg, out byte bb))
                    {
                        borderLumSum += (br + bg + bb) / 3;
                        borderCount++;
                    }
                }

                if (borderCount == 0 || ((double)borderLumSum / borderCount) - interiorMeanLum < 35.0)
                {
                    continue;
                }

                int vStep = Math.Max(1, (iy1 - iy0) / 6);
                int vHits = 0;
                int vTotal = 0;
                for (int sy = iy0; sy <= iy1; sy += vStep)
                {
                    vTotal += 2;
                    if (HasBorderNearX(frame, bx0, sy))
                    {
                        vHits++;
                    }

                    if (HasBorderNearX(frame, bx1, sy))
                    {
                        vHits++;
                    }
                }

                if (vTotal == 0)
                {
                    continue;
                }

                double verticalRatio = (double)vHits / vTotal;
                if (verticalRatio < 0.65)
                {
                    continue;
                }

                candidates.Add(new CandidateBox(bx0, top.Y, bx1, bot.Y, darkRatio, verticalRatio));
            }
        }

        if (candidates.Count < 2)
        {
            return LoginDetectionResult.NotDetected;
        }

        candidates.Sort(static (a, b) => (b.DarkRatio + b.VerticalRatio).CompareTo(a.DarkRatio + a.VerticalRatio));

        var dedup = new List<CandidateBox>();
        foreach (CandidateBox candidate in candidates)
        {
            bool overlaps = false;
            foreach (CandidateBox existing in dedup)
            {
                if (Math.Abs(candidate.X0 - existing.X0) < 8 && Math.Abs(candidate.Y0 - existing.Y0) < 8)
                {
                    overlaps = true;
                    break;
                }
            }

            if (!overlaps)
            {
                dedup.Add(candidate);
            }
        }

        double bestScore = -1.0;
        CandidateBox? bestId = null;
        CandidateBox? bestPw = null;

        for (int i = 0; i < dedup.Count; i++)
        {
            CandidateBox a = dedup[i];
            int ha = a.Y1 - a.Y0;
            int bw = a.X1 - a.X0;

            for (int j = 0; j < dedup.Count; j++)
            {
                CandidateBox b = dedup[j];
                if (b.Y0 <= a.Y1)
                {
                    continue;
                }

                int hb = b.Y1 - b.Y0;
                int gap = b.Y0 - a.Y1;
                if (Math.Abs(a.X0 - b.X0) > 5 || Math.Abs(a.X1 - b.X1) > 5)
                {
                    continue;
                }

                if (Math.Abs(ha - hb) > Math.Max(4, (int)(ha * 0.25)))
                {
                    continue;
                }

                if (gap < 2 || gap > Math.Max(18, (int)(ha * 0.95)))
                {
                    continue;
                }

                int leftX0 = Math.Max(0, a.X0 - (int)(bw * 0.60));
                int leftX1 = Math.Max(leftX0 + 1, a.X0 - Math.Max(4, bw / 30));
                int leftStepY = Math.Max(2, ha / 5);
                int leftStepX = Math.Max(2, (leftX1 - leftX0) / 16);
                int leftDark = 0;
                int leftTotal = 0;

                for (int sy = a.Y0; sy < b.Y1; sy += leftStepY)
                {
                    for (int sx = leftX0; sx < leftX1; sx += leftStepX)
                    {
                        if (!frame.TryGetPixel(sx, sy, out byte r, out byte g, out byte bl))
                        {
                            continue;
                        }

                        leftTotal++;
                        if (IsDarkPixel(r, g, bl))
                        {
                            leftDark++;
                        }
                    }
                }

                double leftDarkRatio = leftTotal == 0 ? 0.0 : (double)leftDark / leftTotal;
                if (leftDarkRatio < 0.65)
                {
                    continue;
                }

                // Reward presence of the dark Server dropdown box below PW at the same row pitch.
                double serverBonus = 0.0;
                int srvY0 = b.Y1 + gap;
                int srvY1 = srvY0 + hb;
                if (srvY1 < h - 2)
                {
                    int srvStepY = Math.Max(1, hb / 4);
                    int srvStepX = Math.Max(2, bw / 16);
                    int srvX1 = b.X0 + (int)(bw * 0.55);
                    int srvDark = 0;
                    int srvTotal = 0;
                    for (int sy = srvY0 + 2; sy < srvY1 - 1; sy += srvStepY)
                    {
                        for (int sx = b.X0 + 4; sx < srvX1; sx += srvStepX)
                        {
                            if (!frame.TryGetPixel(sx, sy, out byte r, out byte g, out byte bl))
                            {
                                continue;
                            }

                            srvTotal++;
                            if (IsDarkPixel(r, g, bl))
                            {
                                srvDark++;
                            }
                        }
                    }

                    if (srvTotal > 0 && (double)srvDark / srvTotal >= 0.55)
                    {
                        serverBonus = 1.0;
                    }
                }

                double score = a.DarkRatio + a.VerticalRatio + b.DarkRatio + b.VerticalRatio + (leftDarkRatio * 2.0) + serverBonus;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestId = a;
                    bestPw = b;
                }
            }
        }

        if (bestId is null || bestPw is null)
        {
            return LoginDetectionResult.NotDetected;
        }

        CandidateBox idBox = bestId.Value;
        CandidateBox pwBox = bestPw.Value;

        var idRect = new Rect2D(
            frame.Bounds.Left + idBox.X0,
            frame.Bounds.Top + idBox.Y0,
            frame.Bounds.Left + idBox.X1 + 1,
            frame.Bounds.Top + idBox.Y1 + 1);

        var pwRect = new Rect2D(
            frame.Bounds.Left + pwBox.X0,
            frame.Bounds.Top + pwBox.Y0,
            frame.Bounds.Left + pwBox.X1 + 1,
            frame.Bounds.Top + pwBox.Y1 + 1);

        return new LoginDetectionResult(true, idRect, pwRect, bestScore);
    }

    private static bool HasBorderNearX(ScreenFrame frame, int x, int y)
    {
        for (int dx = -2; dx <= 2; dx++)
        {
            int px = x + dx;
            if (px >= 0 && px < frame.Width
                && frame.TryGetPixel(px, y, out byte r, out byte g, out byte b)
                && IsBorderPixel(r, g, b))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBorderPixel(byte r, byte g, byte b)
    {
        int lum = (r + g + b) / 3;
        return lum >= 40 && r >= 42 && g >= 36 && (r - b) >= -15 && (r - b) <= 120;
    }

    private static bool IsDarkPixel(byte r, byte g, byte b)
    {
        return r <= 48 && g <= 48 && b <= 48;
    }

    public static bool IsCaretPresentInField(ScreenFrame? frame, Rect2D fieldScreenRect)
    {
        if (frame is null || !fieldScreenRect.IsValid)
        {
            return false;
        }

        int x0 = Math.Max(0, fieldScreenRect.Left - frame.Bounds.Left + 2);
        int x1 = Math.Min(frame.Width - 1, fieldScreenRect.Right - frame.Bounds.Left - 3);
        int y0 = Math.Max(0, fieldScreenRect.Top - frame.Bounds.Top + 2);
        int y1 = Math.Min(frame.Height - 1, fieldScreenRect.Bottom - frame.Bounds.Top - 3);

        int innerHeight = y1 - y0 + 1;
        if (x1 <= x0 || innerHeight < 6)
        {
            return false;
        }

        int minCaretRun = Math.Max(6, (int)(innerHeight * 0.42));

        for (int x = x0; x <= x1; x++)
        {
            int curRun = 0;
            int bestRun = 0;
            int bestStartY = 0;

            for (int y = y0; y <= y1; y++)
            {
                if (frame.TryGetPixel(x, y, out byte r, out byte g, out byte b) && IsCaretBrightPixel(r, g, b))
                {
                    curRun++;
                    if (curRun > bestRun)
                    {
                        bestRun = curRun;
                        bestStartY = y - curRun + 1;
                    }
                }
                else
                {
                    curRun = 0;
                }
            }

            if (bestRun < minCaretRun)
            {
                continue;
            }

            // Verify this is a thin vertical bar (dark on at least one adjacent column across >= 60% of the run).
            int darkSideHits = 0;
            int endY = bestStartY + bestRun - 1;
            for (int y = bestStartY; y <= endY; y++)
            {
                bool leftDark = x - 2 >= x0
                    && frame.TryGetPixel(x - 2, y, out byte lr, out byte lg, out byte lb)
                    && lr <= 65 && lg <= 65 && lb <= 65;
                bool rightDark = x + 2 <= x1
                    && frame.TryGetPixel(x + 2, y, out byte rr, out byte rg, out byte rb)
                    && rr <= 65 && rg <= 65 && rb <= 65;

                if (leftDark || rightDark)
                {
                    darkSideHits++;
                }
            }

            if ((double)darkSideHits / bestRun >= 0.60)
            {
                return true;
            }
        }

        return false;
    }

    public static double ComputeSceneMeanLuminance(ScreenFrame? frame)
    {
        if (frame is null || frame.Width < 160 || frame.Height < 120)
        {
            return 0.0;
        }

        int x0 = (int)(frame.Width * 0.10);
        int x1 = (int)(frame.Width * 0.90);
        int y0 = (int)(frame.Height * 0.16);
        int y1 = (int)(frame.Height * 0.82);
        int stepX = Math.Max(4, (x1 - x0) / 48);
        int stepY = Math.Max(4, (y1 - y0) / 32);

        long sum = 0;
        int count = 0;
        for (int y = y0; y <= y1; y += stepY)
        {
            for (int x = x0; x <= x1; x += stepX)
            {
                if (!frame.TryGetPixel(x, y, out byte r, out byte g, out byte b))
                {
                    continue;
                }

                sum += (r + g + b) / 3;
                count++;
            }
        }

        return count == 0 ? 0.0 : (double)sum / count;
    }

    private static bool IsCaretBrightPixel(byte r, byte g, byte b)
    {
        int max = Math.Max(r, Math.Max(g, b));
        int min = Math.Min(r, Math.Min(g, b));
        return r >= 165 && g >= 165 && b >= 165 && (max - min) <= 45;
    }
}
