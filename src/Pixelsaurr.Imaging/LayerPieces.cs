using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>
/// Layers larger than the canvas. A layer keeps what is outside in up to four pieces, one per side, so that a photo
/// moved a little costs a thin strip and not a second photo (docs/DECISIONS.md D-049).
/// </summary>
public static class LayerPieces
{
    /// <summary>Farther than any layer gets, and safe to add up.</summary>
    private const int Far = 1 << 28;

    public static PixelRect Everywhere => PixelRect.FromEdges(-Far, -Far, Far, Far);

    /// <summary>The layer and what it has outside, moved by (<paramref name="dx"/>, <paramref name="dy"/>), with its opacity and blend mode.</summary>
    public static IEnumerable<LayerState> States(RasterLayer layer, int dx = 0, int dy = 0)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var canvas = LayerState.Of(layer) with { OffsetX = dx, OffsetY = dy };
        return layer.Effects is not null ? [canvas] : layer.Outside.Select(p => canvas with { Pixels = p.Pixels, Mask = layer.IsMaskOn ? p.Mask : null, OffsetX = p.X + dx, OffsetY = p.Y + dy }).Prepend(canvas);
    }

    /// <summary>The same as they are, without opacity or blend mode.</summary>
    public static IEnumerable<LayerState> Plain(RasterLayer layer, int dx = 0, int dy = 0)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return Plain(new LayerPiece(layer.Pixels, 0, 0, layer.Mask), layer.Outside, dx, dy);
    }

    public static IEnumerable<LayerState> Plain(LayerPiece canvas, IReadOnlyList<LayerPiece> outside, int dx = 0, int dy = 0) =>
        outside.Prepend(canvas).Select(p => Plain(p.Pixels, p.X + dx, p.Y + dy, p.Mask));

    public static LayerState Plain(PixelBuffer pixels, int x, int y, LayerMask? mask = null) => new(pixels, true, 1, BlendMode.Normal, x, y, mask);

    /// <summary>The contents of a layer together in one buffer, also what is hidden.</summary>
    private static PixelBuffer Join(IEnumerable<LayerState> content, PixelRect rect) => Compositor.Flatten([.. content.Select(s => s with { Mask = null })], rect);

    /// <summary>What is hidden of those contents; null when nothing is. What nobody painted is not hidden.</summary>
    private static LayerMask? JoinMasks(IEnumerable<LayerState> content, PixelRect rect, byte around = 255)
    {
        LayerMask? result = null;
        foreach (var state in content.Where(s => s.Mask is not null))
        {
            result ??= LayerMask.Filled(rect.Width, rect.Height, around);
            var part = Bounds(state).Intersect(rect);
            for (var y = part.Y; y < part.Bottom; y++)
            {
                state.Mask!.Coverage.AsSpan(((y - state.OffsetY) * state.Mask.Width) + part.X - state.OffsetX, part.Width)
                    .CopyTo(result.Coverage.AsSpan(((y - rect.Y) * rect.Width) + part.X - rect.X));
            }
        }

        return result;
    }

    /// <summary>The mask of a folder in another place. What comes in from beyond it is as the mask says.</summary>
    public static LayerMask Shift(LayerMask mask, int dx, int dy)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var moved = JoinMasks([Plain(PixelBuffer.Empty(mask.Width, mask.Height), dx, dy, mask)], new PixelRect(0, 0, mask.Width, mask.Height), mask.Around)!;
        return new LayerMask(mask.Width, mask.Height, moved.Coverage) { Around = mask.Around };
    }

    private static LayerMask? Turn(LayerMask? mask, Func<PixelBuffer, PixelBuffer> transform) =>
        mask is null ? null : LayerMask.FromPixels(transform(mask.ToPixels()), mask.Around);

    /// <summary>What <paramref name="content"/> has outside a canvas, only inside <paramref name="keep"/>.</summary>
    public static IReadOnlyList<LayerPiece> Outside(IReadOnlyList<LayerState> content, int width, int height, PixelRect? keep = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var canvas = new PixelRect(0, 0, width, height);
        PixelRect[] sides =
        [
            PixelRect.FromEdges(-Far, -Far, Far, 0), PixelRect.FromEdges(-Far, height, Far, Far),
            PixelRect.FromEdges(-Far, 0, 0, height), PixelRect.FromEdges(width, 0, Far, height),
        ];
        var pieces = new List<LayerPiece>();
        foreach (var side in sides)
        {
            var region = side.Intersect(keep ?? Everywhere);
            var area = Limit(content.Aggregate(PixelRect.Empty, (r, s) => r.Union(Bounds(s).Intersect(region))), canvas);
            if (!area.IsEmpty && RasterOps.Extract(Join(content, area), null) is var (pixels, x, y))
            {
                var place = new PixelRect(x + area.X, y + area.Y, pixels.Width, pixels.Height);
                pieces.Add(new LayerPiece(pixels, place.X, place.Y, JoinMasks(content, place)));
            }
        }

        return pieces;
    }

    /// <summary><paramref name="layer"/> with other content, divided between the canvas and the outside.</summary>
    public static RasterLayer Place(RasterLayer layer, IReadOnlyList<LayerState> content, int width, int height) =>
        layer.WithPixels(Join(content, new PixelRect(0, 0, width, height)), Outside(content, width, height), JoinMasks(content, new PixelRect(0, 0, width, height)));

    /// <summary>The same, but leaving out for good what <paramref name="content"/> hides.</summary>
    public static RasterLayer Bake(RasterLayer layer, IReadOnlyList<LayerState> content, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(content);
        var canvas = new PixelRect(0, 0, width, height);
        var shown = content.Where(s => Bounds(s).Intersect(canvas) != Bounds(s)).Select(s =>
        {
            if (s.Mask is null && s.Effects is null)
            {
                return s;
            }

            var area = Limit(Bounds(s), canvas);
            var alone = s with { IsVisible = true, Opacity = 1, BlendMode = BlendMode.Normal };
            return new LayerState(Compositor.Flatten([alone], area), s.IsVisible, s.Opacity, s.BlendMode, area.X, area.Y);
        });
        return layer.WithPixels(Compositor.Flatten(content, width, height), Outside([.. shown], width, height), null);
    }

    /// <summary>Only what is inside <paramref name="rect"/>.</summary>
    public static RasterLayer Crop(RasterLayer layer, PixelRect rect)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return layer.WithPixels(RasterTransforms.Reframe(layer.Pixels, rect.Width, rect.Height, -rect.X, -rect.Y), [], JoinMasks([Plain(layer.Pixels, 0, 0, layer.Mask)], rect, layer.Mask?.Around ?? 255) is { } kept ? new LayerMask(kept.Width, kept.Height, kept.Coverage) { Around = layer.Mask!.Around } : null);
    }

    /// <summary>
    /// The same layer on a canvas of another size. A side that is trimmed loses what goes beyond it; one that is not
    /// keeps what the layer still has outside.
    /// </summary>
    public static RasterLayer Reframe(RasterLayer layer, int width, int height, int offsetX, int offsetY, uint? fill = null)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var content = Plain(layer, offsetX, offsetY).ToList();
        var keep = PixelRect.FromEdges(
            offsetX < 0 ? 0 : -Far, offsetY < 0 ? 0 : -Far,
            offsetX + layer.Pixels.Width > width ? width : Far, offsetY + layer.Pixels.Height > height ? height : Far);
        IEnumerable<LayerState> background = fill is { } color ? [Plain(RasterTransforms.Reframe(new PixelBuffer(1, 1), width, height, -1, -1, color), 0, 0)] : [];
        return layer.WithPixels(Join([.. background, .. content], new PixelRect(0, 0, width, height)), Outside(content, width, height, keep),
            JoinMasks(content, new PixelRect(0, 0, width, height)));
    }

    /// <summary>Turns or flips the layer; <paramref name="matrix"/> says where <paramref name="transform"/> takes each point.</summary>
    public static RasterLayer Transform(RasterLayer layer, Func<PixelBuffer, PixelBuffer> transform, SKMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(transform);
        return layer.WithPixels(transform(layer.Pixels), [.. layer.Outside.Select(p =>
        {
            var to = matrix.MapRect(SKRect.Create(p.X, p.Y, p.Pixels.Width, p.Pixels.Height));
            return new LayerPiece(transform(p.Pixels), (int)Math.Round(to.Left), (int)Math.Round(to.Top), Turn(p.Mask, transform));
        })], Turn(layer.Mask, transform));
    }

    /// <exception cref="ImageException">What is outside would be too large.</exception>
    public static RasterLayer Resize(RasterLayer layer, int width, int height, ResampleMethod method, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var (scaleX, scaleY) = ((double)width / layer.Pixels.Width, (double)height / layer.Pixels.Height);
        var outside = new List<LayerPiece>();
        foreach (var piece in layer.Outside)
        {
            // Edges are rounded, not sizes: pieces that touched keep touching.
            var (left, top) = (Math.Round(piece.X * scaleX), Math.Round(piece.Y * scaleY));
            var (right, bottom) = (Math.Round((piece.X + piece.Pixels.Width) * scaleX), Math.Round((piece.Y + piece.Pixels.Height) * scaleY));
            if (right <= left || bottom <= top)
            {
                continue;
            }

            if ((right - left) * (bottom - top) > ImageImporter.MaxPixels)
            {
                throw new ImageException(ImageError.TooLarge, $"{right - left:0} × {bottom - top:0}");
            }

            PixelBuffer Scale(PixelBuffer pixels) => RasterTransforms.Resize(pixels, (int)(right - left), (int)(bottom - top), method, cancellationToken);
            outside.Add(new LayerPiece(Scale(piece.Pixels), (int)left, (int)top, Turn(piece.Mask, Scale)));
        }

        PixelBuffer ScaleCanvas(PixelBuffer pixels) => RasterTransforms.Resize(pixels, width, height, method, cancellationToken);
        var resized = layer.WithPixels(ScaleCanvas(layer.Pixels), outside, Turn(layer.Mask, ScaleCanvas));
        resized.Effects = layer.Effects?.Scale(Math.Sqrt(scaleX * scaleY));
        return resized;
    }

    /// <summary>Everything painted on the layer, inside and outside the canvas, cut to its size; null when it is empty.</summary>
    public static LayerPiece? Content(RasterLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var painted = RasterOps.Extract(layer.Pixels, null) is var (pixels, x, y)
            ? new LayerPiece(pixels, x, y, JoinMasks([Plain(layer.Pixels, 0, 0, layer.Mask)], new PixelRect(x, y, pixels.Width, pixels.Height)))
            : null;
        if (layer.Outside.Count == 0)
        {
            return painted;
        }

        var states = Plain(layer).ToList();
        var bounds = layer.Outside.Select(p => Bounds(Plain(p.Pixels, p.X, p.Y))).Aggregate(painted is null ? PixelRect.Empty : Bounds(Plain(painted.Pixels, painted.X, painted.Y)), (a, b) => a.Union(b));
        var area = Limit(bounds, new PixelRect(0, 0, layer.Pixels.Width, layer.Pixels.Height));
        return area.IsEmpty ? painted : new LayerPiece(Join(states, area), area.X, area.Y, JoinMasks(states, area));
    }

    private static PixelRect Bounds(LayerState state) => state.Effects is not null
        ? LayerEffectsRenderer.Bounds(state)
        : new PixelRect(state.OffsetX, state.OffsetY, state.Pixels.Width, state.Pixels.Height);

    /// <summary>The part of <paramref name="area"/> nearest to the canvas that fits in one buffer. Only drawings very far away get here.</summary>
    private static PixelRect Limit(PixelRect area, PixelRect canvas)
    {
        for (var margin = Far; area.Area > ImageImporter.MaxPixels; margin /= 2)
        {
            area = area.Intersect(canvas.Inflate(margin));
        }

        return area;
    }
}
