using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>Pixel operations used by the editing tools (flood fill, eyedropper, move, clear).</summary>
public static class RasterOps
{
    /// <summary>
    /// Region similar to the pixel at (x, y): every channel (premultiplied BGRA) within <paramref name="tolerance"/> (0–255).
    /// Contiguous uses a scanline flood fill; otherwise every matching pixel in the image. Returns an image-sized mask.
    /// </summary>
    public static (byte[] Mask, PixelRect Bounds) FloodRegion(PixelBuffer buffer, int x, int y, int tolerance, bool contiguous)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var (w, h) = (buffer.Width, buffer.Height);
        var mask = new byte[w * h];
        if (x < 0 || y < 0 || x >= w || y >= h)
        {
            return (mask, PixelRect.Empty);
        }

        return FloodFill.Run(w, h, new SimilarTo(buffer.Pixels, [BitConverter.ToUInt32(buffer.Pixels, ((y * w) + x) * 4)], tolerance), [(x, y)], contiguous);
    }

    /// <summary>Unpremultiplied color of the composite at (x, y), or null outside the image.</summary>
    public static SKColor? Sample(IReadOnlyList<LayerState> layers, int width, int height, int x, int y)
    {
        if (x < 0 || y < 0 || x >= width || y >= height)
        {
            return null;
        }

        using var bitmap = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            Compositor.Composite(layers, new PixelRect(x, y, 1, 1), canvas);
        }

        return bitmap.GetPixel(0, 0);
    }

    /// <summary>
    /// New buffer with the selected pixels moved by (dx, dy): the selection area is cleared and its
    /// content (weighted by the mask) is drawn over the result at the new position.
    /// </summary>
    public static PixelBuffer MoveSelected(PixelBuffer source, RasterSelection selection, int dx, int dy)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(selection);
        var floating = new PixelBuffer(source.Width, source.Height);
        var result = source.Clone();
        var b = selection.Bounds;
        for (var y = b.Y; y < b.Bottom; y++)
        {
            for (var x = b.X; x < b.Right; x++)
            {
                var m = selection.Mask[(y * source.Width) + x];
                if (m == 0)
                {
                    continue;
                }

                var i = (y * source.Stride) + (x * 4);
                for (var c = 0; c < 4; c++)
                {
                    floating.Pixels[i + c] = PixelMath.Mul(source.Pixels[i + c], m);
                    result.Pixels[i + c] = PixelMath.Mul(source.Pixels[i + c], 255 - m);
                }
            }
        }

        using var target = new PinnedPixels(result);
        using var surface = target.CreateSurface();
        using var pinned = new PinnedPixels(floating);
        using var image = pinned.CreateImage();
        surface.Canvas.DrawImage(image, dx, dy);
        surface.Flush();
        result.MarkPainted(b with { X = b.X + dx, Y = b.Y + dy });
        return result;
    }

    /// <summary>Copy of what is painted inside the selection (or anywhere), cut to its size; null when there is nothing.</summary>
    public static (PixelBuffer Pixels, int X, int Y)? Extract(PixelBuffer source, RasterSelection? selection)
    {
        ArgumentNullException.ThrowIfNull(source);
        var area = source.Painted.Intersect(selection?.Bounds ?? source.Painted);
        if (area.IsEmpty)
        {
            return null;
        }

        var alpha = new byte[area.Width * area.Height];
        for (var y = 0; y < area.Height; y++)
        {
            for (var x = 0; x < area.Width; x++)
            {
                var a = source.Pixels[((area.Y + y) * source.Stride) + ((area.X + x) * 4) + 3];
                alpha[(y * area.Width) + x] = selection is null ? a : PixelMath.Mul(a, selection.At(area.X + x, area.Y + y));
            }
        }

        var painted = RasterSelection.ComputeBounds(alpha, area.Width, area.Height);
        if (painted.IsEmpty)
        {
            return null;
        }

        var rect = painted with { X = painted.X + area.X, Y = painted.Y + area.Y };
        var result = PixelBuffer.CopyOf(rect.Width, rect.Height, PixelCopy.Read(source, rect));
        if (selection is not null)
        {
            for (var y = 0; y < rect.Height; y++)
            {
                for (var x = 0; x < rect.Width; x++)
                {
                    var m = selection.At(rect.X + x, rect.Y + y);
                    if (m == 255)
                    {
                        continue;
                    }

                    var i = (y * result.Stride) + (x * 4);
                    for (var c = 0; c < 4; c++)
                    {
                        result.Pixels[i + c] = PixelMath.Mul(result.Pixels[i + c], m);
                    }
                }
            }
        }

        return (result, rect.X, rect.Y);
    }

    /// <summary>Makes the selected pixels transparent (weighted by the mask) inside an undo recorder.</summary>
    public static PixelRect ClearSelected(PixelEditRecorder recorder, RasterSelection selection)
    {
        ArgumentNullException.ThrowIfNull(recorder);
        ArgumentNullException.ThrowIfNull(selection);
        using var stroke = new PaintStroke(recorder, null, SKColors.Black, 1, erase: true);
        return stroke.AddMask(selection.Mask, selection.Bounds);
    }
}
