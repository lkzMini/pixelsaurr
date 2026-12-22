namespace Pixelsaurr.Core.Documents;

/// <summary>
/// Raster pixels as 32-bit BGRA, premultiplied alpha, tightly packed (stride = width × 4).
/// This matches SkiaSharp's native N32 layout on little-endian platforms, so Imaging can wrap it without copying.
/// </summary>
public sealed class PixelBuffer
{
    public const int BytesPerPixel = 4;

    /// <summary>Buffers from this size up live on the pinned heap, so the display can share them without copying.</summary>
    public const int PinnedThreshold = 1 << 20;

    public PixelBuffer(int width, int height)
        : this(width, height, Allocate(checked(width * height * BytesPerPixel)))
    {
        IsPinned = Pixels.Length >= PinnedThreshold;
    }

    public PixelBuffer(int width, int height, byte[] pixels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.Length != checked(width * height * BytesPerPixel))
        {
            throw new ArgumentException($"Expected {width * height * BytesPerPixel} bytes, got {pixels.Length}.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public int Stride => Width * BytesPerPixel;

    public byte[] Pixels { get; }

    public long ByteCount => Pixels.LongLength;

    /// <summary>True when <see cref="Pixels"/> never moves in memory, so a native image may point at it.</summary>
    public bool IsPinned { get; }

    public PixelBuffer Clone()
    {
        var copy = new PixelBuffer(Width, Height);
        Pixels.CopyTo(copy.Pixels, 0);
        return copy;
    }

    /// <summary>A pinned copy of pixels that came from elsewhere (a decoder's array), so the original can be freed.</summary>
    public static PixelBuffer CopyOf(int width, int height, ReadOnlySpan<byte> pixels)
    {
        var buffer = new PixelBuffer(width, height);
        pixels.CopyTo(buffer.Pixels);
        return buffer;
    }

    private static byte[] Allocate(int length) =>
        length >= PinnedThreshold ? GC.AllocateArray<byte>(length, pinned: true) : new byte[length];

    /// <summary>Fills every pixel with an opaque or transparent color given as straight (non-premultiplied) BGRA.</summary>
    public void Fill(byte blue, byte green, byte red, byte alpha)
    {
        var b = (byte)(blue * alpha / 255);
        var g = (byte)(green * alpha / 255);
        var r = (byte)(red * alpha / 255);
        var span = Pixels.AsSpan();
        for (var i = 0; i < span.Length; i += BytesPerPixel)
        {
            span[i] = b;
            span[i + 1] = g;
            span[i + 2] = r;
            span[i + 3] = alpha;
        }
    }
}
