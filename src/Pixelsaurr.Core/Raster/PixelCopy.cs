using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

public static class PixelCopy
{
    /// <summary>Copies a rectangle of <paramref name="source"/> into a new tightly packed array.</summary>
    public static byte[] Read(PixelBuffer source, PixelRect rect)
    {
        var rowBytes = rect.Width * PixelBuffer.BytesPerPixel;
        var result = new byte[rowBytes * rect.Height];
        for (var row = 0; row < rect.Height; row++)
        {
            Array.Copy(source.Pixels, ((rect.Y + row) * source.Stride) + (rect.X * PixelBuffer.BytesPerPixel), result, row * rowBytes, rowBytes);
        }

        return result;
    }

    /// <summary>Writes a tightly packed rectangle back into <paramref name="target"/>.</summary>
    public static void Write(PixelBuffer target, PixelRect rect, byte[] data)
    {
        var rowBytes = rect.Width * PixelBuffer.BytesPerPixel;
        for (var row = 0; row < rect.Height; row++)
        {
            Array.Copy(data, row * rowBytes, target.Pixels, ((rect.Y + row) * target.Stride) + (rect.X * PixelBuffer.BytesPerPixel), rowBytes);
        }
    }

    /// <summary>Copies a rectangle between two buffers (same or different sizes).</summary>
    public static void Copy(PixelBuffer source, PixelRect sourceRect, PixelBuffer target, int targetX, int targetY)
    {
        var rowBytes = sourceRect.Width * PixelBuffer.BytesPerPixel;
        for (var row = 0; row < sourceRect.Height; row++)
        {
            Array.Copy(
                source.Pixels, ((sourceRect.Y + row) * source.Stride) + (sourceRect.X * PixelBuffer.BytesPerPixel),
                target.Pixels, ((targetY + row) * target.Stride) + (targetX * PixelBuffer.BytesPerPixel),
                rowBytes);
        }
    }
}
