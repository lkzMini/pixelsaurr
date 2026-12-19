namespace Lienzo.Core.Documents;

/// <summary>
/// Raster pixels as 32-bit BGRA, premultiplied alpha, tightly packed (stride = width × 4).
/// This matches SkiaSharp's native N32 layout on little-endian platforms, so Imaging can wrap it without copying.
/// </summary>
public sealed class PixelBuffer
{
    public const int BytesPerPixel = 4;

    public PixelBuffer(int width, int height)
        : this(width, height, new byte[checked(width * height * BytesPerPixel)])
    {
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

    public PixelBuffer Clone() => new(Width, Height, (byte[])Pixels.Clone());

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
