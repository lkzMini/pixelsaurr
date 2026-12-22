using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>
/// For every pixel of a picture, the lowest tolerance that takes it as background. It is worked out once; after that,
/// trying another tolerance is only comparing (docs/DECISIONS.md D-057).
/// </summary>
public sealed class BackgroundMap
{
    /// <summary>The way in from the edges is looked for in a copy of this size at most, where the grain of the photo is also gone.</summary>
    private const int MostPixels = 2_500_000;

    /// <summary>What to try when nothing tells the background apart.</summary>
    public const int WhenUnsure = ToleranceGuess.WhenUnsure;

    private const byte Never = 255;

    private BackgroundMap(int width, int height, byte[] anywhere, byte[] connected, int suggested)
    {
        (Width, Height, Anywhere, Connected, SuggestedTolerance) = (width, height, anywhere, connected, suggested);
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>For the background wherever it is: how far each pixel is from its colours.</summary>
    public byte[] Anywhere { get; }

    /// <summary>For the background that is reached from the edges of the picture, without crossing the outline of something.</summary>
    public byte[] Connected { get; }

    /// <summary>The tolerance that suits this picture.</summary>
    public int SuggestedTolerance { get; }

    /// <summary>Null when the edges of the picture have no colour in common.</summary>
    public static BackgroundMap? Of(PixelBuffer pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        var step = StepFor(pixels.Width, pixels.Height, MostPixels);
        var small = Shrink(pixels, step);
        var colors = BackgroundColors.Of(small);
        if (colors.Length == 0)
        {
            return null;
        }

        var near = Distances(small, colors);
        var reached = Reach(near, small, Edges(small.Width, small.Height));
        var suggested = ToleranceGuess.Of(small, reached);
        if (step == 1)
        {
            return new BackgroundMap(pixels.Width, pixels.Height, near, reached, suggested);
        }

        var fine = Distances(pixels, colors);
        return new BackgroundMap(pixels.Width, pixels.Height,
            Enlarge(near, small.Width, small.Height, fine, pixels.Width, step), Enlarge(reached, small.Width, small.Height, fine, pixels.Width, step), suggested);
    }

    /// <summary>
    /// What looks like the point (<paramref name="x"/>, <paramref name="y"/>) and is reached from it without crossing the
    /// outline of something; null outside the picture.
    /// </summary>
    public static RasterSelection? Around(PixelBuffer pixels, int x, int y, int tolerance)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (x < 0 || y < 0 || x >= pixels.Width || y >= pixels.Height)
        {
            return null;
        }

        var step = StepFor(pixels.Width, pixels.Height, MostPixels);
        var small = Shrink(pixels, step);
        var start = (Math.Min(small.Height - 1, y / step) * small.Width) + Math.Min(small.Width - 1, x / step);
        uint[] color = [BitConverter.ToUInt32(small.Pixels, start * 4)];
        var levels = Reach(Distances(small, color), small, [start]);
        if (step > 1)
        {
            levels = Enlarge(levels, small.Width, small.Height, Distances(pixels, color), pixels.Width, step);
        }

        return Selections.FromMask(ColorSelection.Clean(Array.ConvertAll(levels, l => l <= tolerance ? (byte)255 : (byte)0), pixels.Width), pixels.Width, pixels.Height);
    }

    /// <summary>One pixel of every how many makes a copy no larger than <paramref name="most"/>.</summary>
    internal static int StepFor(int width, int height, int most) => Math.Max(1, (int)Math.Ceiling(Math.Sqrt((double)width * height / most)));

    /// <summary>A smaller copy, in which each pixel is the average of a square of the original.</summary>
    internal static PixelBuffer Shrink(PixelBuffer pixels, int step)
    {
        if (step == 1)
        {
            return pixels;
        }

        var small = new PixelBuffer(Math.Max(1, pixels.Width / step), Math.Max(1, pixels.Height / step));
        Parallel.For(0, small.Height, y =>
        {
            Span<int> sum = stackalloc int[4];
            for (var x = 0; x < small.Width; x++)
            {
                sum.Clear();
                var count = 0;
                for (var row = y * step; row < Math.Min(pixels.Height, (y + 1) * step); row++)
                {
                    var line = pixels.Pixels.AsSpan(((row * pixels.Width) + (x * step)) * 4, Math.Min(step, pixels.Width - (x * step)) * 4);
                    for (var i = 0; i < line.Length; i += 4)
                    {
                        (sum[0], sum[1], sum[2], sum[3], count) = (sum[0] + line[i], sum[1] + line[i + 1], sum[2] + line[i + 2], sum[3] + line[i + 3], count + 1);
                    }
                }

                var target = small.Pixels.AsSpan(((y * small.Width) + x) * 4, 4);
                for (var channel = 0; channel < 4; channel++)
                {
                    target[channel] = (byte)(sum[channel] / count);
                }
            }
        });
        return small;
    }

    /// <summary>For each pixel, the largest difference of a channel with the nearest of the colours.</summary>
    private static byte[] Distances(PixelBuffer pixels, uint[] colors)
    {
        var result = new byte[pixels.Width * pixels.Height];
        Parallel.For(0, pixels.Height, y =>
        {
            var row = MemoryMarshal.Cast<byte, uint>(pixels.Pixels.AsSpan(y * pixels.Stride, pixels.Stride));
            var target = result.AsSpan(y * pixels.Width, pixels.Width);
            Span<uint> eight = stackalloc uint[8];
            for (var x = 0; x < row.Length; x += 8)
            {
                var count = Math.Min(8, row.Length - x);
                row.Slice(x, count).CopyTo(eight);
                Nearest(Vector256.Create<uint>(eight), colors).CopyTo(eight);
                for (var i = 0; i < count; i++)
                {
                    target[x + i] = (byte)eight[i];
                }
            }
        });
        return result;
    }

    private static Vector256<uint> Nearest(Vector256<uint> pixels, uint[] colors)
    {
        var nearest = Vector256.Create((uint)Never);
        foreach (var color in colors)
        {
            var (a, b) = (pixels.AsByte(), Vector256.Create(color).AsByte());
            var apart = (Vector256.Max(a, b) - Vector256.Min(a, b)).AsUInt32();
            var pairs = Vector256.Max(apart.AsByte(), (apart >>> 16).AsByte()).AsUInt32();
            var most = Vector256.Max(pairs.AsByte(), (pairs >>> 8).AsByte()).AsUInt32() & Vector256.Create(255u);
            nearest = Vector256.Min(nearest, most);
        }

        return nearest;
    }

    /// <summary>
    /// The way from the starting pixels whose worst step is the smallest. A step costs what the colour is away from
    /// the background, or the contrast it crosses: a fruit of the colour of the table still has an outline.
    /// </summary>
    private static byte[] Reach(byte[] distances, PixelBuffer pixels, IEnumerable<int> starts)
    {
        var (width, height, data) = (pixels.Width, pixels.Height, pixels.Pixels);
        var result = new byte[distances.Length];
        result.AsSpan().Fill(Never);
        var isFinal = new bool[distances.Length];
        var waiting = new Stack<int>[Never];
        for (var i = 0; i < waiting.Length; i++)
        {
            waiting[i] = new Stack<int>();
        }

        foreach (var start in starts)
        {
            Offer(start, distances[start]);
        }

        for (var level = 0; level < waiting.Length; level++)
        {
            while (waiting[level].TryPop(out var i))
            {
                if (isFinal[i])
                {
                    continue;
                }

                isFinal[i] = true;
                var (x, y) = (i % width, i / width);
                if (x > 0)
                {
                    Cross(level, i - 1, Math.Max(i - 2, i - x), x < width - 1 ? i + 1 : i);
                }

                if (x < width - 1)
                {
                    Cross(level, i + 1, Math.Min(i + 2, i - x + width - 1), x > 0 ? i - 1 : i);
                }

                if (y > 0)
                {
                    Cross(level, i - width, y > 1 ? i - (2 * width) : i - width, y < height - 1 ? i + width : i);
                }

                if (y < height - 1)
                {
                    Cross(level, i + width, y < height - 2 ? i + (2 * width) : i + width, y > 0 ? i - width : i);
                }
            }
        }

        return result;

        void Cross(int level, int to, int ahead, int behind)
        {
            var worst = Math.Max(level, distances[to]);
            if (worst < result[to])
            {
                Offer(to, Math.Max(worst, Contrast(data, ahead, behind)));
            }
        }

        void Offer(int i, int worst)
        {
            if (worst < result[i])
            {
                result[i] = (byte)worst;
                waiting[worst].Push(i);
            }
        }
    }

    private static IEnumerable<int> Edges(int width, int height) =>
        Enumerable.Range(0, width).SelectMany(x => (IEnumerable<int>)[x, ((height - 1) * width) + x])
            .Concat(Enumerable.Range(0, height).SelectMany(y => (IEnumerable<int>)[y * width, (y * width) + width - 1]));

    internal static int Contrast(byte[] pixels, int a, int b)
    {
        var p = pixels.AsSpan(a * 4, 4);
        var q = pixels.AsSpan(b * 4, 4);
        return Math.Max(Math.Max(Math.Abs(p[0] - q[0]), Math.Abs(p[1] - q[1])), Math.Max(Math.Abs(p[2] - q[2]), Math.Abs(p[3] - q[3])));
    }

    /// <summary>
    /// Brings the map of the small copy to the size of the picture. Inside an area it stays as it is; where neighbours
    /// differ, each pixel of the picture says by its own colour to which side it belongs.
    /// </summary>
    private static byte[] Enlarge(byte[] small, int smallWidth, int smallHeight, byte[] fine, int width, int step)
    {
        var result = new byte[fine.Length];
        var height = fine.Length / width;
        Parallel.For(0, (height + step - 1) / step, cellRow =>
        {
            for (var cellX = 0; cellX < (width + step - 1) / step; cellX++)
            {
                var (least, most) = (Never, (byte)0);
                for (var y = Math.Max(0, cellRow - 1); y <= Math.Min(smallHeight - 1, cellRow + 1); y++)
                {
                    foreach (var value in small.AsSpan((y * smallWidth) + Math.Clamp(cellX - 1, 0, smallWidth - 1), Math.Clamp(smallWidth - Math.Max(0, cellX - 1), 1, 3)))
                    {
                        (least, most) = (Math.Min(least, value), Math.Max(most, value));
                    }
                }

                for (var y = cellRow * step; y < Math.Min(height, (cellRow + 1) * step); y++)
                {
                    for (var i = (y * width) + (cellX * step); i < (y * width) + Math.Min(width, (cellX + 1) * step); i++)
                    {
                        result[i] = Math.Clamp(fine[i], least, most);
                    }
                }
            }
        });
        return result;
    }
}
