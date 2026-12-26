namespace EZLogin.Core.Models;

public readonly record struct Rect2D(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;

    public bool IsValid => Width > 0 && Height > 0;

    public Point2D Center => new(Left + (Width / 2), Top + (Height / 2));

    public bool Contains(Point2D point)
    {
        return point.X >= Left && point.X < Right && point.Y >= Top && point.Y < Bottom;
    }

    public bool Intersects(Rect2D other)
    {
        return IsValid && other.IsValid
            && Left < other.Right && Right > other.Left
            && Top < other.Bottom && Bottom > other.Top;
    }

    public Point2D Clamp(Point2D point, int margin = 2)
    {
        if (!IsValid)
        {
            return point;
        }

        int safeMarginX = Math.Max(0, Math.Min(margin, (Width - 1) / 2));
        int safeMarginY = Math.Max(0, Math.Min(margin, (Height - 1) / 2));

        int minX = Left + safeMarginX;
        int maxX = Right - 1 - safeMarginX;
        int minY = Top + safeMarginY;
        int maxY = Bottom - 1 - safeMarginY;

        if (maxX < minX)
        {
            minX = Left;
            maxX = Right - 1;
        }

        if (maxY < minY)
        {
            minY = Top;
            maxY = Bottom - 1;
        }

        return new Point2D(Math.Clamp(point.X, minX, maxX), Math.Clamp(point.Y, minY, maxY));
    }

    public static Rect2D Union(Rect2D a, Rect2D b)
    {
        if (!a.IsValid)
        {
            return b;
        }

        if (!b.IsValid)
        {
            return a;
        }

        return new Rect2D(
            Math.Min(a.Left, b.Left),
            Math.Min(a.Top, b.Top),
            Math.Max(a.Right, b.Right),
            Math.Max(a.Bottom, b.Bottom));
    }
}
