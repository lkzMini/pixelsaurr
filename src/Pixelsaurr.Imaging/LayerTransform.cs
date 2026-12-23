using System.Runtime.InteropServices;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>A rectangle that may be turned: <paramref name="Rect"/> as <paramref name="Place"/> puts it on the canvas.</summary>
public readonly record struct LayerBox(Rect2 Rect, Matrix2D Place)
{
    public IReadOnlyList<Point2> Corners => [.. Rect.Corners().Select(Place.Transform)];

    public Point2 Center => Place.Transform(Rect.Center);

    /// <summary>The upright rectangle around it.</summary>
    public Rect2 Bounds => Place.TransformBounds(Rect);
}

/// <summary>
/// Moves, scales and turns layers and folders. Always from the pixels the layer had at first, so that any number of
/// changes costs the quality of only one (docs/DECISIONS.md D-061).
/// </summary>
public static class LayerTransform
{
    private const int BandHeight = 128;
    private const double Exact = 1e-6;

    /// <summary>A layer larger than the canvas keeps at least this much outside of it, ready to be moved in.</summary>
    private const long LeastKept = 16_000_000;

    public static SKMatrix ToSkia(Matrix2D m) => new((float)m.A, (float)m.C, (float)m.E, (float)m.B, (float)m.D, (float)m.F, 0, 0, 1);

    public static Matrix2D FromSkia(SKMatrix m) => new(m.ScaleX, m.SkewY, m.SkewX, m.ScaleY, m.TransX, m.TransY);

    /// <summary>What the layer shows, without what is hidden; null when it shows nothing.</summary>
    /// <param name="turned">Follow the layer when it was turned, instead of an upright rectangle around it.</param>
    public static LayerBox? BoxOf(RasterLayer layer, bool turned = true)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var mask = layer.IsMaskOn ? layer.Mask : null;
        if (layer.Source is { } source)
        {
            // From the original it is exact, so that its size does not drift by going up and down.
            if (turned && !IsUpright(source.Place))
            {
                return new LayerBox(Rect(source.Bounds), source.Place);
            }

            if (mask is null)
            {
                return new LayerBox(source.Place.TransformBounds(Rect(source.Bounds)), Matrix2D.Identity);
            }
        }

        var shown = layer.Outside.Aggregate(Shown(layer.Pixels, mask), (area, p) => Shown(p.Pixels, mask is null ? null : p.Mask) is { IsEmpty: false } part
            ? area.Union(part with { X = part.X + p.X, Y = part.Y + p.Y })
            : area);
        return shown.IsEmpty ? null : new LayerBox(Rect(shown), Matrix2D.Identity);
    }

    /// <summary>The smallest rectangle with everything that is painted and not hidden.</summary>
    public static PixelRect Shown(PixelBuffer pixels, LayerMask? mask = null)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        var area = pixels.Painted;
        var (left, top, right, bottom) = (area.Right, area.Bottom, area.X, area.Y);
        for (var y = area.Y; y < area.Bottom; y++)
        {
            var row = pixels.Pixels.AsSpan(y * pixels.Stride, pixels.Stride);
            var hides = mask is null ? default : mask.Coverage.AsSpan(y * mask.Width, mask.Width);

            var used = MemoryMarshal.Cast<byte, uint>(row)[area.X..area.Right];
            var start = used.IndexOfAnyExcept(0u);
            if (start < 0)
            {
                continue;
            }

            // Only what could make it larger is looked at, so a full photo takes no time.
            var first = area.X + start;
            while (first < area.Right && !IsShown(row, hides, first))
            {
                first++;
            }

            if (first == area.Right)
            {
                continue;
            }

            var last = area.Right - 1;
            while (last >= right && !IsShown(row, hides, last))
            {
                last--;
            }

            (left, right, top, bottom) = (Math.Min(left, first), Math.Max(right, last + 1), Math.Min(top, y), y + 1);
        }

        return right > left ? PixelRect.FromEdges(left, top, right, bottom) : PixelRect.Empty;
    }

    private static bool IsShown(ReadOnlySpan<byte> row, ReadOnlySpan<byte> hides, int x) => row[(x * 4) + 3] != 0 && (hides.IsEmpty || hides[x] != 0);

    private static Rect2 Rect(PixelRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    /// <summary>It neither turns nor slants.</summary>
    public static bool IsUpright(Matrix2D matrix) => Math.Abs(matrix.B) < Exact && Math.Abs(matrix.C) < Exact;

    /// <summary>The layer after <paramref name="change"/>, which is in pixels of the canvas.</summary>
    public static RasterLayer Apply(RasterLayer layer, Matrix2D change, bool isSmooth = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if ((layer.Source ?? SourceOf(layer)) is not { } source)
        {
            return layer;
        }

        var (width, height) = (layer.Pixels.Width, layer.Pixels.Height);
        var place = Settled(source.Place * change);
        var bounds = place.TransformBounds(Rect(source.Bounds));
        var kept = Kept(PixelRect.Enclosing(bounds.Left + Exact, bounds.Top + Exact, bounds.Right - Exact, bounds.Bottom - Exact), width, height);
        var canvas = new PixelRect(0, 0, width, height);
        var mask = layer.Mask is null ? null : layer.MaskSource ?? MaskOf(layer);
        var maskPlace = mask is null ? place : Settled(mask.Place * change);

        using var picture = new Picture(source.Pixels, source.Bounds, place, isSmooth, cancellationToken);
        using var hidden = mask is null ? null : new Picture(mask.Mask, maskPlace, isSmooth, cancellationToken);
        var outside = new List<LayerPiece>();
        foreach (var area in Around(kept, canvas))
        {
            outside.Add(new LayerPiece(picture.Draw(area.Width, area.Height, area, area), area.X, area.Y, hidden?.DrawMask(area)));
        }

        var result = layer.WithPixels(picture.Draw(width, height, canvas, kept.Intersect(canvas)), outside, hidden?.DrawMask(canvas));
        result.Effects = layer.Effects?.Scale(change.UniformScale);
        result.Source = source.At(place, result);
        result.MaskSource = result.Mask is { } now ? mask!.At(maskPlace, now) : null;
        return result;
    }

    public static RasterFolder Apply(RasterFolder folder, Matrix2D change, bool isSmooth = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (folder.Mask is not { } mask)
        {
            return folder;
        }

        var source = folder.MaskSource ?? new MaskSource(mask, Matrix2D.Identity);
        var place = Settled(source.Place * change);
        using var picture = new Picture(source.Mask, place, isSmooth, cancellationToken);
        var result = folder.WithMask(picture.DrawMask(new PixelRect(0, 0, mask.Width, mask.Height), source.Mask.Around));
        result.MaskSource = source.At(place, result.Mask!);
        return result;
    }

    /// <summary>Tells <paramref name="after"/> that it is what <paramref name="before"/> was, taken elsewhere by <paramref name="change"/> with everything it had.</summary>
    public static void Follow(RasterItem before, RasterItem after, Matrix2D change)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (before.MaskSource is { } mask && after.Mask is { } shown)
        {
            after.MaskSource = mask.At(Settled(mask.Place * change), shown);
        }

        if (before is RasterLayer { Source: { } source } && after is RasterLayer layer)
        {
            layer.Source = source.At(Settled(source.Place * change), layer);
        }
    }

    /// <summary>The same after leaving out what is beyond the canvas for good: the original only counts if it lost nothing.</summary>
    public static void FollowTrimmed(RasterItem before, RasterItem after, Matrix2D change, int width, int height)
    {
        if (before is not RasterLayer { Source: { } source })
        {
            Follow(before, after, change);
            return;
        }

        var bounds = (source.Place * change).TransformBounds(Rect(source.Bounds));
        if (new Rect2(0, 0, width, height).Inflate(Exact).Contains(bounds))
        {
            Follow(before, after, change);
        }
    }

    /// <summary>A picture on a layer of its own that keeps all its pixels, whatever the size it is seen at.</summary>
    public static RasterLayer Place(string name, PixelBuffer picture, Matrix2D place, int width, int height, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(picture);
        var empty = new RasterLayer(name, PixelBuffer.Empty(width, height));
        empty.Source = new LayerSource(picture, new PixelRect(0, 0, picture.Width, picture.Height), Matrix2D.Identity).At(Matrix2D.Identity, empty);
        return Apply(empty, place, cancellationToken: cancellationToken);
    }

    private static LayerSource? SourceOf(RasterLayer layer)
    {
        if (layer.Outside.Count == 0)
        {
            var shown = Shown(layer.Pixels);
            if (shown.IsEmpty)
            {
                return null;
            }

            // The undo step keeps the whole buffer anyway: only a small drawing is worth copying apart.
            if (shown.Area * 2 >= layer.Pixels.Painted.Area)
            {
                return new LayerSource(layer.Pixels, shown, Matrix2D.Identity);
            }
        }

        return LayerPieces.Content(layer) is { } content
            ? new LayerSource(content.Pixels, new PixelRect(0, 0, content.Pixels.Width, content.Pixels.Height), Matrix2D.Translation(content.X, content.Y))
            : null;
    }

    private static MaskSource MaskOf(RasterLayer layer) => layer.Outside.Count > 0 && LayerPieces.Content(layer) is { Mask: { } joined } content
        ? new MaskSource(joined, Matrix2D.Translation(content.X, content.Y))
        : new MaskSource(layer.Mask!, Matrix2D.Identity);

    /// <summary>Without the small errors of adding up turns and scales, so that coming back is coming back exactly.</summary>
    private static Matrix2D Settled(Matrix2D m)
    {
        static double Near(double v) => Math.Abs(v - Math.Round(v)) < Exact ? Math.Round(v) : v;
        return new Matrix2D(Near(m.A), Near(m.B), Near(m.C), Near(m.D), Near(m.E), Near(m.F));
    }

    /// <summary>The part of a layer that is worth having ready. The rest is still in its source.</summary>
    private static PixelRect Kept(PixelRect area, int width, int height)
    {
        var canvas = new PixelRect(0, 0, width, height);
        var limit = Math.Max(canvas.Area * 4, LeastKept);
        for (var margin = Math.Max(width, height) * 4; area.Area > limit; margin /= 2)
        {
            area = area.Intersect(canvas.Inflate(margin));
        }

        return area;
    }

    /// <summary>What of <paramref name="area"/> is above, below and at the sides of the canvas.</summary>
    private static IEnumerable<PixelRect> Around(PixelRect area, PixelRect canvas)
    {
        var middle = area.Intersect(PixelRect.FromEdges(area.X, 0, area.Right, canvas.Height));
        return new[]
        {
            area.Intersect(PixelRect.FromEdges(area.X, area.Y, area.Right, 0)), area.Intersect(PixelRect.FromEdges(area.X, canvas.Height, area.Right, area.Bottom)),
            middle.Intersect(PixelRect.FromEdges(area.X, 0, 0, canvas.Height)), middle.Intersect(PixelRect.FromEdges(canvas.Width, 0, area.Right, canvas.Height)),
        }.Where(r => !r.IsEmpty);
    }

    /// <summary>A source ready to be drawn in its place, made smaller by halves first so that nothing is skipped.</summary>
    private sealed class Picture : IDisposable
    {
        private readonly List<IDisposable> _held = [];
        private readonly SKImage _image;
        private readonly SKMatrix _matrix;
        private readonly SKRect _part;
        private readonly SKSamplingOptions _sampling;
        private readonly bool _isExact;
        private readonly CancellationToken _token;

        public Picture(LayerMask mask, Matrix2D place, bool isSmooth, CancellationToken token)
            : this(mask.ToPixels(), new PixelRect(0, 0, mask.Width, mask.Height), place, isSmooth, token)
        {
        }

        public Picture(PixelBuffer pixels, PixelRect part, Matrix2D place, bool isSmooth, CancellationToken token)
        {
            _token = token;
            _image = Hold(Hold(new PinnedPixels(pixels)).CreateImage());
            _isExact = IsExact(place);
            var (scaleX, scaleY) = (Math.Sqrt((place.A * place.A) + (place.B * place.B)), Math.Sqrt((place.C * place.C) + (place.D * place.D)));
            var (shrunkX, shrunkY) = (1.0, 1.0);
            while (isSmooth && ((scaleX < 0.6 && _image.Width > 1) || (scaleY < 0.6 && _image.Height > 1)))
            {
                var (width, height) = (scaleX < 0.6 ? (_image.Width + 1) / 2 : _image.Width, scaleY < 0.6 ? (_image.Height + 1) / 2 : _image.Height);
                var (x, y) = ((double)width / _image.Width, (double)height / _image.Height);
                var smaller = new PixelBuffer(width, height);
                Fill(smaller, _image, SKMatrix.CreateScale((float)x, (float)y), new SKSamplingOptions(SKFilterMode.Linear), new PixelRect(0, 0, width, height));
                _image = Hold(Hold(new PinnedPixels(smaller)).CreateImage());
                (shrunkX, shrunkY, scaleX, scaleY) = (shrunkX * x, shrunkY * y, scaleX / x, scaleY / y);
            }

            _part = SKRect.Create((float)(part.X * shrunkX), (float)(part.Y * shrunkY), (float)(part.Width * shrunkX), (float)(part.Height * shrunkY));
            _matrix = ToSkia(Matrix2D.Scale(1 / shrunkX, 1 / shrunkY) * place);
            _sampling = _isExact || !isSmooth ? new SKSamplingOptions(SKFilterMode.Nearest) : new SKSamplingOptions(SKCubicResampler.CatmullRom);
        }

        private T Hold<T>(T held)
            where T : IDisposable
        {
            _held.Add(held);
            return held;
        }

        /// <summary>Only quarter turns, mirrors and whole pixels: every pixel goes to one pixel.</summary>
        private static bool IsExact(Matrix2D m) => new[] { m.A, m.B, m.C, m.D, m.E, m.F }.All(v => v == Math.Round(v))
            && Math.Abs(m.Determinant) == 1 && Math.Abs(m.A) + Math.Abs(m.B) == 1;

        /// <summary>What falls on <paramref name="view"/>; the rest of the buffer is empty. <paramref name="area"/> is where there is something.</summary>
        public PixelBuffer Draw(int width, int height, PixelRect view, PixelRect area)
        {
            var result = PixelBuffer.Empty(width, height);
            if (!area.IsEmpty)
            {
                var painted = area with { X = area.X - view.X, Y = area.Y - view.Y };
                result.MarkPainted(painted);
                Bands(result, painted, canvas =>
                {
                    canvas.Translate(-view.X, -view.Y);
                    canvas.Concat(_matrix);
                    using var part = SKShader.CreateImage(_image, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, _sampling);
                    using var brush = new SKPaint { Shader = part, IsAntialias = !_isExact };
                    canvas.DrawRect(_part, brush);
                });
            }

            return result;
        }

        /// <param name="around">What it says beyond its edges; without it, the same as at the edge.</param>
        public LayerMask DrawMask(PixelRect view, byte? around = null)
        {
            var result = new PixelBuffer(view.Width, view.Height);
            Bands(result, new PixelRect(0, 0, view.Width, view.Height), canvas =>
            {
                canvas.Translate(-view.X, -view.Y);
                using var shader = SKShader.CreateImage(_image, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, _sampling);
                using var brush = new SKPaint { Shader = shader, IsAntialias = !_isExact };
                if (around is { } value)
                {
                    canvas.Clear(new SKColor(value, value, value));
                    canvas.Concat(_matrix);
                    canvas.DrawRect(_part, brush);
                }
                else
                {
                    canvas.Concat(_matrix);
                    canvas.DrawPaint(brush);
                }
            });
            return LayerMask.FromPixels(result, around ?? 255);
        }

        private void Fill(PixelBuffer target, SKImage image, SKMatrix matrix, SKSamplingOptions sampling, PixelRect area) => Bands(target, area, canvas =>
        {
            using var shader = SKShader.CreateImage(image, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, sampling, matrix);
            using var brush = new SKPaint { Shader = shader, BlendMode = SKBlendMode.Src };
            canvas.DrawPaint(brush);
        });

        private void Bands(PixelBuffer target, PixelRect area, Action<SKCanvas> draw)
        {
            using var output = new PinnedPixels(target);
            Parallel.For(0, (area.Height + BandHeight - 1) / BandHeight, new ParallelOptions { CancellationToken = _token }, band =>
            {
                var y = area.Y + (band * BandHeight);
                var info = PinnedPixels.Layout.WithSize(area.Width, Math.Min(BandHeight, area.Bottom - y));
                using var surface = SKSurface.Create(info, output.Address + (y * target.Stride) + (area.X * PixelBuffer.BytesPerPixel), target.Stride);
                surface.Canvas.Translate(-area.X, -y);
                draw(surface.Canvas);
                surface.Flush();
            });
        }

        public void Dispose()
        {
            for (var i = _held.Count - 1; i >= 0; i--)
            {
                _held[i].Dispose();
            }
        }
    }
}
