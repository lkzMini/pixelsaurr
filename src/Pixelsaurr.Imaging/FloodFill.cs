using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

internal interface IPixelTest
{
    bool Matches(int index);
}

/// <summary>Every channel (premultiplied BGRA) is within the tolerance of one of the colours, of which there can be 32.</summary>
internal readonly struct SimilarTo : IPixelTest
{
    private readonly byte[] _pixels;

    /// <summary>For each value of each channel, one bit per colour that it is near to: all the colours are compared at once.</summary>
    private readonly uint[] _near;

    public SimilarTo(byte[] pixels, uint[] colors, int tolerance)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(colors.Length, 32);
        _pixels = pixels;
        _near = new uint[4 * 256];
        for (var color = 0; color < colors.Length; color++)
        {
            for (var channel = 0; channel < 4; channel++)
            {
                var value = (int)((colors[color] >> (channel * 8)) & 0xFF);
                for (var v = Math.Max(0, value - tolerance); v <= Math.Min(255, value + tolerance); v++)
                {
                    _near[(channel * 256) + v] |= 1u << color;
                }
            }
        }
    }

    public bool Matches(int index)
    {
        var i = index * 4;
        return (_near[_pixels[i]] & _near[256 + _pixels[i + 1]] & _near[512 + _pixels[i + 2]] & _near[768 + _pixels[i + 3]]) != 0;
    }
}

/// <summary>Finds the pixels that pass a test: those connected to the seeds (scanline fill), or all of them.</summary>
internal static class FloodFill
{
    public static (byte[] Mask, PixelRect Bounds) Run<TTest>(int width, int height, TTest test, IEnumerable<(int X, int Y)> seeds, bool contiguous)
        where TTest : struct, IPixelTest
    {
        var mask = new byte[width * height];
        if (!contiguous)
        {
            Parallel.For(0, height, y =>
            {
                for (var i = y * width; i < (y + 1) * width; i++)
                {
                    mask[i] = test.Matches(i) ? (byte)255 : (byte)0;
                }
            });
            return (mask, RasterSelection.ComputeBounds(mask, width, height));
        }

        int left = width, right = -1, top = height, bottom = -1;
        var stack = new Stack<(int X, int Y)>(seeds);
        while (stack.TryPop(out var seed))
        {
            var row = seed.Y * width;
            var x0 = seed.X;
            if (mask[row + x0] != 0 || !test.Matches(row + x0))
            {
                continue;
            }

            while (x0 > 0 && mask[row + x0 - 1] == 0 && test.Matches(row + x0 - 1))
            {
                x0--;
            }

            var x1 = seed.X;
            while (x1 < width - 1 && mask[row + x1 + 1] == 0 && test.Matches(row + x1 + 1))
            {
                x1++;
            }

            mask.AsSpan(row + x0, x1 - x0 + 1).Fill(255);
            (left, right, top, bottom) = (Math.Min(left, x0), Math.Max(right, x1), Math.Min(top, seed.Y), Math.Max(bottom, seed.Y));
            foreach (var y in (ReadOnlySpan<int>)[seed.Y - 1, seed.Y + 1])
            {
                if (y < 0 || y >= height)
                {
                    continue;
                }

                var inRun = false;
                for (var x = x0; x <= x1; x++)
                {
                    var open = mask[(y * width) + x] == 0 && test.Matches((y * width) + x);
                    if (open && !inRun)
                    {
                        stack.Push((x, y));
                    }

                    inRun = open;
                }
            }
        }

        return (mask, right < 0 ? PixelRect.Empty : PixelRect.FromEdges(left, top, right + 1, bottom + 1));
    }
}
