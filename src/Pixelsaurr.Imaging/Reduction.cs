using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>Pictures made smaller by a whole number of times, each pixel the average of those it takes the place of.</summary>
internal static class Reduction
{
    /// <summary>Enough points of each square for the average, however many pixels it has. Rows cost more to read than what is next to it.</summary>
    private const int RowsPerSquare = 2;
    private const int ColumnsPerSquare = 4;

    /// <summary>The last row and column can stand for part of a square, so sizes are rounded up.</summary>
    public static PixelBuffer Of(PixelBuffer source, int factor)
    {
        var painted = PixelRect.FromEdges(source.Painted.X / factor, source.Painted.Y / factor, Up(source.Painted.Right, factor), Up(source.Painted.Bottom, factor));
        var result = PixelBuffer.Empty(Up(source.Width, factor), Up(source.Height, factor));
        result.MarkPainted(painted);
        var (down, across) = (Math.Max(1, factor / RowsPerSquare), Math.Max(1, factor / ColumnsPerSquare));
        Parallel.For(painted.Y, painted.Bottom, y =>
        {
            var output = result.Pixels.AsSpan(y * result.Stride, result.Stride);
            for (var x = painted.X; x < painted.Right; x++)
            {
                var (b, g, r, a, count) = (0, 0, 0, 0, 0);
                for (var sy = y * factor; sy < Math.Min((y + 1) * factor, source.Height); sy += down)
                {
                    var row = source.Pixels.AsSpan(sy * source.Stride, source.Stride);
                    for (var sx = x * factor; sx < Math.Min((x + 1) * factor, source.Width); sx += across)
                    {
                        var i = sx * PixelBuffer.BytesPerPixel;
                        b += row[i];
                        g += row[i + 1];
                        r += row[i + 2];
                        a += row[i + 3];
                        count++;
                    }
                }

                var half = count / 2;
                var o = x * PixelBuffer.BytesPerPixel;
                output[o] = (byte)((b + half) / count);
                output[o + 1] = (byte)((g + half) / count);
                output[o + 2] = (byte)((r + half) / count);
                output[o + 3] = (byte)((a + half) / count);
            }
        });
        return result;
    }

    public static LayerMask Of(LayerMask source, int factor)
    {
        var (width, height) = (Up(source.Width, factor), Up(source.Height, factor));
        var coverage = new byte[width * height];
        var (down, across) = (Math.Max(1, factor / RowsPerSquare), Math.Max(1, factor / ColumnsPerSquare));
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                var (sum, count) = (0, 0);
                for (var sy = y * factor; sy < Math.Min((y + 1) * factor, source.Height); sy += down)
                {
                    for (var sx = x * factor; sx < Math.Min((x + 1) * factor, source.Width); sx += across)
                    {
                        sum += source.Coverage[(sy * source.Width) + sx];
                        count++;
                    }
                }

                coverage[(y * width) + x] = (byte)((sum + (count / 2)) / count);
            }
        });
        return new LayerMask(width, height, coverage) { Around = source.Around };
    }

    private static int Up(int length, int factor) => (length + factor - 1) / factor;
}
