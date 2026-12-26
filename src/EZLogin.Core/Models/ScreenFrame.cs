namespace EZLogin.Core.Models;

public sealed class ScreenFrame
{
    public ScreenFrame(Rect2D bounds, int width, int height, byte[] bgraPixels)
    {
        Bounds = bounds;
        Width = width;
        Height = height;
        BgraPixels = bgraPixels ?? throw new ArgumentNullException(nameof(bgraPixels));
    }

    public Rect2D Bounds { get; }

    public int Width { get; }

    public int Height { get; }

    public byte[] BgraPixels { get; }

    public bool TryGetPixel(int localX, int localY, out byte r, out byte g, out byte b)
    {
        if (localX < 0 || localX >= Width || localY < 0 || localY >= Height)
        {
            r = 0;
            g = 0;
            b = 0;
            return false;
        }

        int index = ((localY * Width) + localX) * 4;
        if (index + 2 >= BgraPixels.Length)
        {
            r = 0;
            g = 0;
            b = 0;
            return false;
        }

        b = BgraPixels[index];
        g = BgraPixels[index + 1];
        r = BgraPixels[index + 2];
        return true;
    }

    public bool IsMostlyBlack()
    {
        if (Width <= 0 || Height <= 0 || BgraPixels.Length < 4)
        {
            return true;
        }

        int limit = BgraPixels.Length - 3;
        for (int i = 0; i < limit; i += 16)
        {
            if (BgraPixels[i] > 0 || BgraPixels[i + 1] > 0 || BgraPixels[i + 2] > 0)
            {
                return false;
            }
        }

        return true;
    }

    public ScreenFrame Crop(int localX, int localY, int cropWidth, int cropHeight)
    {
        int x0 = Math.Clamp(localX, 0, Math.Max(0, Width - 1));
        int y0 = Math.Clamp(localY, 0, Math.Max(0, Height - 1));
        int x1 = Math.Clamp(x0 + cropWidth, x0, Width);
        int y1 = Math.Clamp(y0 + cropHeight, y0, Height);
        int cw = Math.Max(0, x1 - x0);
        int ch = Math.Max(0, y1 - y0);

        byte[] output = new byte[cw * ch * 4];
        int rowBytes = cw * 4;
        for (int y = 0; y < ch; y++)
        {
            int srcOffset = (((y0 + y) * Width) + x0) * 4;
            int dstOffset = y * rowBytes;
            if (srcOffset + rowBytes <= BgraPixels.Length)
            {
                Buffer.BlockCopy(BgraPixels, srcOffset, output, dstOffset, rowBytes);
            }
        }

        return new ScreenFrame(new Rect2D(Bounds.Left + x0, Bounds.Top + y0, Bounds.Left + x1, Bounds.Top + y1), cw, ch, output);
    }

    public ScreenFrame UpscaleNearest(int factor)
    {
        if (factor <= 1 || Width <= 0 || Height <= 0)
        {
            return this;
        }

        int nw = Width * factor;
        int nh = Height * factor;
        byte[] output = new byte[nw * nh * 4];

        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int src = ((y * Width) + x) * 4;
                if (src + 3 >= BgraPixels.Length)
                {
                    continue;
                }

                byte b = BgraPixels[src];
                byte g = BgraPixels[src + 1];
                byte r = BgraPixels[src + 2];
                byte a = BgraPixels[src + 3];

                for (int dy = 0; dy < factor; dy++)
                {
                    int dstRow = ((y * factor) + dy) * nw;
                    for (int dx = 0; dx < factor; dx++)
                    {
                        int dst = (dstRow + (x * factor) + dx) * 4;
                        output[dst] = b;
                        output[dst + 1] = g;
                        output[dst + 2] = r;
                        output[dst + 3] = a;
                    }
                }
            }
        }

        return new ScreenFrame(Bounds, nw, nh, output);
    }
}
