using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>
/// Removes what was painted over: covers it with a nearby part of the same layer whose surroundings look alike, and
/// shifts its colours so that they meet those of the edge (docs/DECISIONS.md D-052). Long strokes are done by pieces, each with
/// the place that suits it best.
/// </summary>
public static class SpotHealer
{
    private const int MostSamples = 400;

    /// <summary>What was painted over, in the coordinates of the image.</summary>
    private sealed record Hole(byte[] Coverage, bool[] Pending, PixelRect Rect)
    {
        public bool IsPending(int x, int y) => Rect.Contains(x, y) && Pending[((y - Rect.Y) * Rect.Width) + x - Rect.X];

        public byte CoverageAt(int x, int y) => Coverage[((y - Rect.Y) * Rect.Width) + x - Rect.X];
    }

    public static PixelRect Heal(PixelEditRecorder recorder, IReadOnlyList<SKPoint> path, double diameter, RasterSelection? selection)
    {
        ArgumentNullException.ThrowIfNull(recorder);
        ArgumentNullException.ThrowIfNull(path);
        var pixels = recorder.Layer.Pixels;
        if (path.Count == 0 || Cover(path, (float)diameter, recorder.Grid.Bounds) is not { } hole)
        {
            return PixelRect.Empty;
        }

        recorder.Touch(hole.Rect);
        var size = Math.Clamp((int)(diameter * 2), 24, 256);
        for (var y = hole.Rect.Y; y < hole.Rect.Bottom; y += size)
        {
            for (var x = hole.Rect.X; x < hole.Rect.Right; x += size)
            {
                HealPiece(pixels, hole, new PixelRect(x, y, size, size).Intersect(hole.Rect), Math.Clamp((int)(diameter / 4), 3, 12), selection);
            }
        }

        return hole.Rect;
    }

    private static unsafe Hole? Cover(IReadOnlyList<SKPoint> points, float diameter, PixelRect image)
    {
        using var path = new SKPath();
        path.MoveTo(points[0]);
        foreach (var point in points.Skip(1).DefaultIfEmpty(points[0]))
        {
            path.LineTo(point);
        }

        var bounds = path.Bounds;
        var reach = (diameter / 2) + 2;
        var rect = PixelRect.Enclosing(bounds.Left - reach, bounds.Top - reach, bounds.Right + reach, bounds.Bottom + reach).Intersect(image);
        if (rect.IsEmpty)
        {
            return null;
        }

        var coverage = new byte[rect.Width * rect.Height];
        fixed (byte* p = coverage)
        {
            using var surface = SKSurface.Create(new SKImageInfo(rect.Width, rect.Height, SKColorType.Alpha8, SKAlphaType.Premul), (IntPtr)p, rect.Width);
            using var paint = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = diameter + 1, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
            };
            surface.Canvas.Translate(-rect.X, -rect.Y);
            surface.Canvas.DrawPath(path, paint);
            surface.Flush();
        }

        return new Hole(coverage, Array.ConvertAll(coverage, c => c > 0), rect);
    }

    private static void HealPiece(PixelBuffer pixels, Hole hole, PixelRect piece, int ringWidth, RasterSelection? selection)
    {
        var inside = Points(piece, hole.IsPending);
        if (inside.Count == 0)
        {
            return;
        }

        var tight = PixelRect.FromEdges(inside.Min(p => p.X), inside.Min(p => p.Y), inside.Max(p => p.X) + 1, inside.Max(p => p.Y) + 1);
        var patch = tight.Inflate(ringWidth).Intersect(new PixelRect(0, 0, pixels.Width, pixels.Height));
        var ring = Points(patch, (x, y) => !hole.IsPending(x, y));
        if (ring.Count > 0 && FindSource(pixels, hole, tight, Sample(inside), Sample(ring)) is var (dx, dy))
        {
            var shift = Shift(pixels, hole, patch, dx, dy);
            foreach (var (x, y) in inside)
            {
                var m = (int)hole.CoverageAt(x, y);
                if (selection is not null)
                {
                    m = PixelMath.Mul(m, selection.At(x, y));
                }

                var (target, source) = (((y * pixels.Width) + x) * 4, (((y + dy) * pixels.Width) + x + dx) * 4);
                var local = (((y - patch.Y) * patch.Width) + x - patch.X) * 4;
                var alpha = (byte)Math.Clamp(pixels.Pixels[source + 3] + shift[local + 3], 0, 255);
                for (var c = 0; c < 4; c++)
                {
                    var healed = c == 3 ? alpha : (byte)Math.Clamp(MathF.Round(pixels.Pixels[source + c] + shift[local + c]), 0, alpha);
                    pixels.Pixels[target + c] = PixelMath.Mix(pixels.Pixels[target + c], healed, m);
                }
            }
        }

        foreach (var (x, y) in inside)
        {
            hole.Pending[((y - hole.Rect.Y) * hole.Rect.Width) + x - hole.Rect.X] = false;
        }
    }

    private static List<(int X, int Y)> Points(PixelRect rect, Func<int, int, bool> belongs)
    {
        var points = new List<(int, int)>();
        for (var y = rect.Y; y < rect.Bottom; y++)
        {
            for (var x = rect.X; x < rect.Right; x++)
            {
                if (belongs(x, y))
                {
                    points.Add((x, y));
                }
            }
        }

        return points;
    }

    private static (int X, int Y)[] Sample(List<(int X, int Y)> points)
    {
        var count = Math.Min(MostSamples, points.Count);
        return [.. Enumerable.Range(0, count).Select(i => points[(int)((long)i * points.Count / count)])];
    }

    /// <summary>The offset of the best place around: first in large steps, then closer and closer to the best one.</summary>
    private static (int X, int Y)? FindSource(PixelBuffer pixels, Hole hole, PixelRect tight, (int X, int Y)[] inside, (int X, int Y)[] ring)
    {
        var size = Math.Max(tight.Width, tight.Height);
        var step = Math.Max(2, size / 6);
        var reach = Math.Max(48, size * 3) / step * step;
        var span = (2 * reach / step) + 1;
        var best = new (double Cost, int X, int Y)[span];
        Parallel.For(0, span, row =>
        {
            var dy = (row * step) - reach;
            best[row] = Enumerable.Range(0, span).Select(i => (i * step) - reach)
                .Select(dx => (Cost(pixels, hole, inside, ring, dx, dy), dx, dy)).MinBy(c => c.Item1);
        });
        var found = best.MinBy(c => c.Cost);
        for (step /= 2; step >= 1 && found.Cost < double.MaxValue; step /= 2)
        {
            var (_, x, y) = found;
            foreach (var (sx, sy) in (ReadOnlySpan<(int, int)>)[(-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1)])
            {
                var cost = Cost(pixels, hole, inside, ring, x + (sx * step), y + (sy * step));
                if (cost < found.Cost)
                {
                    found = (cost, x + (sx * step), y + (sy * step));
                }
            }
        }

        return found.Cost < double.MaxValue ? (found.X, found.Y) : null;
    }

    /// <summary>
    /// How badly a place suits: what its surroundings differ in once the average difference is taken out (that one is
    /// corrected afterwards, so it counts little), what stands out inside it, and how far it is.
    /// </summary>
    private static double Cost(PixelBuffer pixels, Hole hole, (int X, int Y)[] inside, (int X, int Y)[] ring, int dx, int dy)
    {
        var data = pixels.Pixels;
        Span<double> sum = stackalloc double[4];
        Span<double> around = stackalloc double[4];
        double squares = 0;
        foreach (var (x, y) in ring)
        {
            var (sx, sy) = (x + dx, y + dy);
            if (sx < 0 || sy < 0 || sx >= pixels.Width || sy >= pixels.Height || hole.IsPending(sx, sy))
            {
                return double.MaxValue;
            }

            var (target, source) = (((y * pixels.Width) + x) * 4, ((sy * pixels.Width) + sx) * 4);
            for (var c = 0; c < 4; c++)
            {
                var difference = data[target + c] - data[source + c];
                sum[c] += difference;
                around[c] += data[source + c];
                squares += difference * difference;
            }
        }

        double means = 0;
        for (var c = 0; c < 4; c++)
        {
            means += sum[c] * sum[c] / ring.Length;
            around[c] /= ring.Length;
        }

        double standsOut = 0;
        foreach (var (x, y) in inside)
        {
            var (sx, sy) = (x + dx, y + dy);
            if (sx < 0 || sy < 0 || sx >= pixels.Width || sy >= pixels.Height || hole.IsPending(sx, sy))
            {
                return double.MaxValue;
            }

            for (var c = 0; c < 4; c++)
            {
                var difference = data[(((sy * pixels.Width) + sx) * 4) + c] - around[c];
                standsOut += difference * difference;
            }
        }

        return ((squares - (0.9 * means)) / ring.Length) + (0.25 * standsOut / inside.Length) + (0.02 * Math.Sqrt((dx * dx) + (dy * dy)));
    }

    /// <summary>
    /// How much to add to the copied colours, per channel: around the hole, exactly what is missing to match; inside,
    /// a smooth passage between those values (averages at half the size, over and over, and back).
    /// </summary>
    private static float[] Shift(PixelBuffer pixels, Hole hole, PixelRect patch, int dx, int dy)
    {
        var (values, weights) = (new float[patch.Width * patch.Height * 4], new float[patch.Width * patch.Height]);
        for (var y = 0; y < patch.Height; y++)
        {
            for (var x = 0; x < patch.Width; x++)
            {
                var (px, py) = (patch.X + x, patch.Y + y);
                var (sx, sy) = (px + dx, py + dy);
                if (hole.IsPending(px, py) || sx < 0 || sy < 0 || sx >= pixels.Width || sy >= pixels.Height || hole.IsPending(sx, sy))
                {
                    continue;
                }

                var i = (y * patch.Width) + x;
                weights[i] = 1;
                for (var c = 0; c < 4; c++)
                {
                    values[(i * 4) + c] = pixels.Pixels[(((py * pixels.Width) + px) * 4) + c] - pixels.Pixels[(((sy * pixels.Width) + sx) * 4) + c];
                }
            }
        }

        Fill(values, weights, patch.Width, patch.Height);
        return values;
    }

    private static void Fill(float[] values, float[] weights, int width, int height)
    {
        if (width == 1 && height == 1 || !weights.Contains(0))
        {
            return;
        }

        var (w, h) = ((width + 1) / 2, (height + 1) / 2);
        var (half, halfWeights) = (new float[w * h * 4], new float[w * h]);
        for (var i = 0; i < weights.Length; i++)
        {
            if (weights[i] > 0)
            {
                var j = (i / width / 2 * w) + (i % width / 2);
                halfWeights[j]++;
                for (var c = 0; c < 4; c++)
                {
                    half[(j * 4) + c] += values[(i * 4) + c];
                }
            }
        }

        for (var j = 0; j < halfWeights.Length; j++)
        {
            for (var c = 0; c < 4 && halfWeights[j] > 0; c++)
            {
                half[(j * 4) + c] /= halfWeights[j];
            }
        }

        Fill(half, halfWeights, w, h);
        for (var i = 0; i < weights.Length; i++)
        {
            if (weights[i] > 0)
            {
                continue;
            }

            var (fx, fy) = (Math.Clamp(((i % width) - 0.5f) / 2, 0, w - 1), Math.Clamp(((i / width) - 0.5f) / 2, 0, h - 1));
            var (x0, y0) = ((int)fx, (int)fy);
            var (x1, y1, tx, ty) = (Math.Min(x0 + 1, w - 1), Math.Min(y0 + 1, h - 1), fx - x0, fy - y0);
            for (var c = 0; c < 4; c++)
            {
                var top = (half[(((y0 * w) + x0) * 4) + c] * (1 - tx)) + (half[(((y0 * w) + x1) * 4) + c] * tx);
                var bottom = (half[(((y1 * w) + x0) * 4) + c] * (1 - tx)) + (half[(((y1 * w) + x1) * 4) + c] * tx);
                values[(i * 4) + c] = (top * (1 - ty)) + (bottom * ty);
            }

            weights[i] = 1;
        }
    }
}
