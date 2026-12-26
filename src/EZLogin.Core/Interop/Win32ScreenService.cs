using System.Runtime.InteropServices;
using EZLogin.Core.Abstractions;
using EZLogin.Core.Models;

namespace EZLogin.Core.Interop;

public sealed class Win32ScreenService : IWin32ScreenService, IDisposable
{
    private const int MaxCachedSlots = 4;

    private readonly object _captureLock = new();
    private readonly List<DibSlot> _slots = new(MaxCachedSlots);
    private long _tickCounter;
    private bool _disposed;

    ~Win32ScreenService()
    {
        Dispose(disposing: false);
    }

    public ScreenFrame? CaptureRegion(Rect2D screenBounds)
    {
        if (!screenBounds.IsValid)
        {
            return null;
        }

        int width = screenBounds.Width;
        int height = screenBounds.Height;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            lock (_captureLock)
            {
                if (_disposed)
                {
                    return null;
                }

                DibSlot? slot = GetOrCreateSlotLocked(screenDc, width, height);
                if (slot is null)
                {
                    return null;
                }

                if (!NativeMethods.BitBlt(
                    slot.MemoryDc,
                    0,
                    0,
                    width,
                    height,
                    screenDc,
                    screenBounds.Left,
                    screenBounds.Top,
                    NativeMethods.SRCCOPY))
                {
                    return null;
                }

                byte[] pixels = new byte[slot.ByteCount];
                Marshal.Copy(slot.BitsPtr, pixels, 0, slot.ByteCount);
                return new ScreenFrame(screenBounds, width, height, pixels);
            }
        }
        finally
        {
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    private DibSlot? GetOrCreateSlotLocked(IntPtr screenDc, int width, int height)
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            DibSlot existing = _slots[i];
            if (existing.Width == width && existing.Height == height)
            {
                existing.LastUsedTick = ++_tickCounter;
                return existing;
            }
        }

        DibSlot? created = TryCreateSlot(screenDc, width, height, ++_tickCounter);
        if (created is null)
        {
            return null;
        }

        if (_slots.Count >= MaxCachedSlots)
        {
            int oldestIndex = 0;
            long oldestTick = _slots[0].LastUsedTick;
            for (int i = 1; i < _slots.Count; i++)
            {
                if (_slots[i].LastUsedTick < oldestTick)
                {
                    oldestTick = _slots[i].LastUsedTick;
                    oldestIndex = i;
                }
            }

            DibSlot evicted = _slots[oldestIndex];
            _slots.RemoveAt(oldestIndex);
            evicted.Dispose();
        }

        _slots.Add(created);
        return created;
    }

    private static DibSlot? TryCreateSlot(IntPtr screenDc, int width, int height, long tick)
    {
        IntPtr memoryDc = IntPtr.Zero;
        IntPtr dibBitmap = IntPtr.Zero;
        IntPtr previousBitmap = IntPtr.Zero;

        try
        {
            memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memoryDc == IntPtr.Zero)
            {
                return null;
            }

            int byteCount = width * height * 4;
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeMethods.BI_RGB,
                    biSizeImage = (uint)byteCount
                }
            };

            dibBitmap = NativeMethods.CreateDIBSection(
                screenDc,
                ref bmi,
                NativeMethods.DIB_RGB_COLORS,
                out IntPtr bitsPtr,
                IntPtr.Zero,
                0);

            if (dibBitmap == IntPtr.Zero || bitsPtr == IntPtr.Zero)
            {
                return null;
            }

            previousBitmap = NativeMethods.SelectObject(memoryDc, dibBitmap);
            if (previousBitmap == IntPtr.Zero)
            {
                return null;
            }

            return new DibSlot(width, height, memoryDc, dibBitmap, previousBitmap, bitsPtr, byteCount, tick);
        }
        catch
        {
            if (previousBitmap != IntPtr.Zero && memoryDc != IntPtr.Zero)
            {
                _ = NativeMethods.SelectObject(memoryDc, previousBitmap);
            }

            if (dibBitmap != IntPtr.Zero)
            {
                _ = NativeMethods.DeleteObject(dibBitmap);
            }

            if (memoryDc != IntPtr.Zero)
            {
                _ = NativeMethods.DeleteDC(memoryDc);
            }

            return null;
        }
    }

    private void Dispose(bool disposing)
    {
        _ = disposing;
        lock (_captureLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int i = 0; i < _slots.Count; i++)
            {
                _slots[i].Dispose();
            }

            _slots.Clear();
        }
    }

    private sealed class DibSlot : IDisposable
    {
        private IntPtr _memoryDc;
        private IntPtr _dibBitmap;
        private IntPtr _previousBitmap;

        public DibSlot(
            int width,
            int height,
            IntPtr memoryDc,
            IntPtr dibBitmap,
            IntPtr previousBitmap,
            IntPtr bitsPtr,
            int byteCount,
            long lastUsedTick)
        {
            Width = width;
            Height = height;
            _memoryDc = memoryDc;
            _dibBitmap = dibBitmap;
            _previousBitmap = previousBitmap;
            BitsPtr = bitsPtr;
            ByteCount = byteCount;
            LastUsedTick = lastUsedTick;
        }

        public int Width { get; }
        public int Height { get; }
        public IntPtr MemoryDc => _memoryDc;
        public IntPtr BitsPtr { get; }
        public int ByteCount { get; }
        public long LastUsedTick { get; set; }

        public void Dispose()
        {
            if (_previousBitmap != IntPtr.Zero && _memoryDc != IntPtr.Zero)
            {
                _ = NativeMethods.SelectObject(_memoryDc, _previousBitmap);
                _previousBitmap = IntPtr.Zero;
            }

            if (_dibBitmap != IntPtr.Zero)
            {
                _ = NativeMethods.DeleteObject(_dibBitmap);
                _dibBitmap = IntPtr.Zero;
            }

            if (_memoryDc != IntPtr.Zero)
            {
                _ = NativeMethods.DeleteDC(_memoryDc);
                _memoryDc = IntPtr.Zero;
            }
        }
    }
}
