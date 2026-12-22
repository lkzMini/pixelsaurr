using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>Operations on 8-bit coverage masks (selections, hidden parts of a layer, shadows), in parallel by rows or columns.</summary>
public static class MaskOps
{
    private const int Strip = 64;

    /// <summary>A new mask with every pair of values combined.</summary>
    public static byte[] Combine(byte[] a, byte[] b, int width, Func<byte, byte, byte> operation)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(operation);
        var result = new byte[a.Length];
        Parallel.For(0, a.Length / width, y =>
        {
            for (var i = y * width; i < (y + 1) * width; i++)
            {
                result[i] = operation(a[i], b[i]);
            }
        });
        return result;
    }

    public static byte[] Invert(byte[] mask, int width)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var result = new byte[mask.Length];
        Parallel.For(0, mask.Length / width, y =>
        {
            for (var i = y * width; i < (y + 1) * width; i++)
            {
                result[i] = (byte)(255 - mask[i]);
            }
        });
        return result;
    }

    /// <summary>
    /// Blurs <paramref name="region"/> of the mask in place: three box blurs, which are as good as a Gaussian one here.
    /// The edge of the region repeats outwards, so what reaches the edge of the image does not fade there.
    /// </summary>
    public static void Blur(byte[] mask, int width, PixelRect region, double sigma)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (region.IsEmpty || sigma <= 0)
        {
            return;
        }

        var radius = Math.Max(1, (int)Math.Round((Math.Sqrt((4 * sigma * sigma) + 1) - 1) / 2));
        Parallel.For(region.Y, region.Bottom, () => new byte[region.Width], (y, _, line) =>
        {
            var row = mask.AsSpan((y * width) + region.X, region.Width);
            if (!row.ContainsAnyExcept(row[0]))
            {
                return line;
            }

            for (var pass = 0; pass < 3; pass++)
            {
                row.CopyTo(line);
                Box(line, row, radius);
            }

            return line;
        }, _ => { });
        Parallel.For(0, (region.Width + Strip - 1) / Strip, strip =>
        {
            var x = region.X + (strip * Strip);
            BlurColumns(mask, width, new PixelRect(x, region.Y, Math.Min(Strip, region.Right - x), region.Height), radius);
        });
    }

    private static void Box(ReadOnlySpan<byte> source, Span<byte> target, int radius)
    {
        var last = source.Length - 1;
        var sum = 0;
        for (var i = -radius; i <= radius; i++)
        {
            sum += source[Math.Clamp(i, 0, last)];
        }

        var size = (2 * radius) + 1;
        for (var i = 0; i <= last; i++)
        {
            target[i] = (byte)((sum + radius) / size);
            sum += source[Math.Min(last, i + radius + 1)] - source[Math.Max(0, i - radius)];
        }
    }

    private static void BlurColumns(byte[] mask, int width, PixelRect strip, int radius)
    {
        var copy = new byte[strip.Width * strip.Height];
        Span<int> sums = stackalloc int[Strip];
        var size = (2 * radius) + 1;
        var last = strip.Height - 1;
        for (var pass = 0; pass < 3; pass++)
        {
            for (var y = 0; y <= last; y++)
            {
                mask.AsSpan(((strip.Y + y) * width) + strip.X, strip.Width).CopyTo(copy.AsSpan(y * strip.Width));
            }

            sums.Clear();
            for (var i = -radius; i <= radius; i++)
            {
                var row = copy.AsSpan(Math.Clamp(i, 0, last) * strip.Width, strip.Width);
                for (var x = 0; x < strip.Width; x++)
                {
                    sums[x] += row[x];
                }
            }

            for (var y = 0; y <= last; y++)
            {
                var target = mask.AsSpan(((strip.Y + y) * width) + strip.X, strip.Width);
                var enters = copy.AsSpan(Math.Min(last, y + radius + 1) * strip.Width, strip.Width);
                var leaves = copy.AsSpan(Math.Max(0, y - radius) * strip.Width, strip.Width);
                for (var x = 0; x < strip.Width; x++)
                {
                    target[x] = (byte)((sums[x] + radius) / size);
                    sums[x] += enters[x] - leaves[x];
                }
            }
        }
    }

    /// <summary>The mask with its edge moved outwards (or inwards, when negative) by some pixels.</summary>
    public static byte[] Grow(byte[] mask, int width, int pixels)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var (current, height) = (mask, mask.Length / width);
        for (var i = 0; i < Math.Abs(pixels); i++)
        {
            // Crosses and squares take turns, so corners come out round.
            current = Spread(current, width, height, square: i % 2 == 1, pixels > 0);
        }

        return current;
    }

    private static byte[] Spread(byte[] mask, int width, int height, bool square, bool outwards)
    {
        var result = new byte[mask.Length];
        Parallel.For(0, height, y =>
        {
            var row = mask.AsSpan(y * width, width);
            var above = mask.AsSpan(Math.Max(0, y - 1) * width, width);
            var below = mask.AsSpan(Math.Min(height - 1, y + 1) * width, width);
            var target = result.AsSpan(y * width, width);
            for (var x = 0; x < width; x++)
            {
                var (left, right) = (Math.Max(0, x - 1), Math.Min(width - 1, x + 1));
                target[x] = outwards
                    ? Math.Max(Math.Max(row[x], Math.Max(row[left], row[right])), Math.Max(above[x], below[x]))
                    : Math.Min(Math.Min(row[x], Math.Min(row[left], row[right])), Math.Min(above[x], below[x]));
                if (square)
                {
                    target[x] = outwards
                        ? Math.Max(target[x], Math.Max(Math.Max(above[left], above[right]), Math.Max(below[left], below[right])))
                        : Math.Min(target[x], Math.Min(Math.Min(above[left], above[right]), Math.Min(below[left], below[right])));
                }
            }
        });
        return result;
    }

    /// <summary>
    /// Softens the staircase of a mask of whole pixels: those next to it are taken in part, according to how many of
    /// their neighbours belong to it.
    /// </summary>
    public static byte[] SmoothEdge(byte[] mask, int width)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var height = mask.Length / width;
        var result = (byte[])mask.Clone();
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                if (mask[(y * width) + x] != 0)
                {
                    continue;
                }

                var sum = 0;
                for (var ny = Math.Max(0, y - 1); ny <= Math.Min(height - 1, y + 1); ny++)
                {
                    for (var nx = Math.Max(0, x - 1); nx <= Math.Min(width - 1, x + 1); nx++)
                    {
                        sum += mask[(ny * width) + nx];
                    }
                }

                result[(y * width) + x] = (byte)(sum / 9);
            }
        });
        return result;
    }
}
