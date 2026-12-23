using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>Immutable view of a layer for compositing on another thread. The offset previews a move.</summary>
/// <param name="Outside">What the layer has beyond the canvas, only when it has effects: its shadow can fall inside.</param>
public record LayerState(PixelBuffer Pixels, bool IsVisible, double Opacity, BlendMode BlendMode, int OffsetX = 0, int OffsetY = 0,
    LayerMask? Mask = null, LayerEffects? Effects = null, IReadOnlyList<LayerPiece>? Outside = null)
{
    public static LayerState Of(RasterLayer layer) => new(layer.Pixels, layer.IsVisible, layer.Opacity, layer.BlendMode,
        Mask: layer.IsMaskOn ? layer.Mask : null, Effects: layer.Effects,
        Outside: layer.Effects is null ? null : [.. layer.Outside.Select(p => layer.IsMaskOn ? p : p with { Mask = null })]);

    /// <summary>The arrangement of a document, bottom to top. <paramref name="change"/> can give other states for a layer.</summary>
    public static LayerState[] Of(IReadOnlyList<LayerNode> tree, Func<RasterLayer, IEnumerable<LayerState>?>? change = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return [.. tree.SelectMany(n => n.Item is RasterLayer layer ? change?.Invoke(layer) ?? [Of(layer)] : [new FolderState((RasterFolder)n.Item, Of(n.Children, change))])];
    }

    /// <summary>Turns or scales it on the screen, after the offset. Only <see cref="LiveView"/> draws it: it is a preview.</summary>
    public SKMatrix? Transform { get; init; }

    /// <summary>Nothing of it reaches the picture.</summary>
    public bool IsNothing => !IsVisible || Opacity <= 0;
}

/// <summary>A folder with what it has inside. Its own <see cref="LayerState.Pixels"/> are empty; the offset only moves its mask.</summary>
public sealed record FolderState : LayerState
{
    private static readonly PixelBuffer NoPixels = PixelBuffer.Empty(1, 1);

    public FolderState(IReadOnlyList<LayerState> children, bool isVisible, double opacity, BlendMode blendMode, LayerMask? mask = null)
        : base(NoPixels, isVisible, opacity, blendMode, Mask: mask)
    {
        Children = children;
    }

    public FolderState(RasterFolder folder, IReadOnlyList<LayerState> children)
        : this(children, folder.IsVisible, folder.Opacity, folder.BlendMode, folder.IsMaskOn ? folder.Mask : null)
    {
    }

    public IReadOnlyList<LayerState> Children { get; init; }

    /// <summary>The folder only keeps things together: what it has inside is drawn as if it were outside.</summary>
    public bool IsOpen => BlendMode == BlendMode.Normal && Opacity >= 1 && Mask is null;

    /// <summary>Something inside blends with what is below the folder.</summary>
    public bool NeedsBackdrop => BlendMode == BlendMode.Normal && !Children.Where(c => !c.IsNothing).All(IsPlain);

    /// <summary>It only covers what is below, so it can be drawn apart and put on top.</summary>
    public static bool IsPlain(LayerState state) => state.BlendMode == BlendMode.Normal && (state is not FolderState folder || !folder.NeedsBackdrop);
}

/// <summary>
/// Layer compositing with Skia's separable blend modes, all in premultiplied alpha
/// (W3C Compositing and Blending formulas; see DECISIONS D-015).
/// </summary>
public static class Compositor
{
    private const int BandHeight = 256;

    private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest);

    public static SKBlendMode ToSkia(BlendMode mode) => mode switch
    {
        BlendMode.Normal => SKBlendMode.SrcOver,
        BlendMode.Multiply => SKBlendMode.Multiply,
        BlendMode.Screen => SKBlendMode.Screen,
        BlendMode.Overlay => SKBlendMode.Overlay,
        BlendMode.Darken => SKBlendMode.Darken,
        BlendMode.Lighten => SKBlendMode.Lighten,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    /// <summary>Composites the visible layers (bottom first) inside <paramref name="rect"/> onto <paramref name="canvas"/> at its origin.</summary>
    public static void Composite(IReadOnlyList<LayerState> layers, PixelRect rect, SKCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(canvas);
        canvas.Clear(SKColors.Transparent);
        if (!ReadsBackdrop(layers))
        {
            Draw(layers, rect, canvas, null);
            return;
        }

        using var surface = SKSurface.Create(PinnedPixels.Layout.WithSize(rect.Width, rect.Height));
        Draw(layers, rect, surface.Canvas, surface);
        using var image = surface.Snapshot();
        canvas.DrawImage(image, 0, 0, Nearest);
    }

    private static bool ReadsBackdrop(IReadOnlyList<LayerState> layers) =>
        layers.OfType<FolderState>().Any(f => !f.IsNothing && (f.IsOpen ? ReadsBackdrop(f.Children) : f.NeedsBackdrop));

    /// <param name="surface">Where <paramref name="canvas"/> draws, for the folders that need to know what is below them.</param>
    private static void Draw(IReadOnlyList<LayerState> layers, PixelRect rect, SKCanvas canvas, SKSurface? surface)
    {
        using var paint = new SKPaint();
        foreach (var layer in layers)
        {
            if (layer.IsNothing)
            {
                continue;
            }

            if (layer is FolderState folder)
            {
                DrawFolder(folder, rect, canvas, surface);
                continue;
            }

            paint.BlendMode = ToSkia(layer.BlendMode);
            paint.Color = Alpha(layer.Opacity);
            if (layer.Effects is not null)
            {
                foreach (var (tile, x, y) in LayerEffectsRenderer.Render(layer, rect))
                {
                    canvas.DrawImage(tile, x - rect.X, y - rect.Y, Nearest, paint);
                }

                continue;
            }

            // A blend mode where the layer has nothing leaves what is below as it is, so only what is painted counts.
            var area = new PixelRect(rect.X - layer.OffsetX, rect.Y - layer.OffsetY, rect.Width, rect.Height).Intersect(layer.Pixels.Painted);
            if (area.IsEmpty)
            {
                continue;
            }

            var source = SKRect.Create(area.X, area.Y, area.Width, area.Height);
            var target = SKRect.Create(area.X + layer.OffsetX - rect.X, area.Y + layer.OffsetY - rect.Y, area.Width, area.Height);
            using var pinned = new PinnedPixels(layer.Pixels);
            using var image = pinned.CreateImage();
            if (layer.Mask is null)
            {
                canvas.DrawImage(image, source, target, Nearest, paint);
                continue;
            }

            canvas.SaveLayer(target, paint);
            canvas.DrawImage(image, source, target, Nearest);
            DrawMask(layer.Mask, source, target, canvas);
            canvas.Restore();
        }
    }

    private static SKColor Alpha(double opacity) => SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255));

    /// <summary>
    /// An open folder draws its layers as if they were loose. One with a blend mode of its own is drawn apart and blended
    /// as one layer. With opacity or a mask, the result is that much of the way between the picture without the folder and with it.
    /// </summary>
    private static void DrawFolder(FolderState folder, PixelRect rect, SKCanvas canvas, SKSurface? surface)
    {
        if (folder.IsOpen)
        {
            Draw(folder.Children, rect, canvas, surface);
            return;
        }

        using var inside = SKSurface.Create(PinnedPixels.Layout.WithSize(rect.Width, rect.Height));
        var mixes = folder.NeedsBackdrop;
        if (mixes)
        {
            using var below = surface!.Snapshot();
            inside.Canvas.DrawImage(below, 0, 0, Nearest);
        }

        Draw(folder.Children, rect, inside.Canvas, inside);
        using var paint = new SKPaint { BlendMode = SKBlendMode.DstIn, Color = Alpha(folder.Opacity) };
        FadeByFolder(folder, rect, inside.Canvas, paint);
        if (mixes)
        {
            paint.BlendMode = SKBlendMode.DstOut;
            FadeByFolder(folder, rect, canvas, paint);
        }

        using var image = inside.Snapshot();
        paint.Color = SKColors.White;
        paint.BlendMode = mixes ? SKBlendMode.Plus : ToSkia(folder.BlendMode);
        canvas.DrawImage(image, 0, 0, Nearest, paint);
    }

    /// <summary>Draws the opacity and mask of a folder. What is beyond the mask is as it says.</summary>
    private static unsafe void FadeByFolder(FolderState folder, PixelRect rect, SKCanvas canvas, SKPaint paint)
    {
        if (folder.Mask is not { } mask)
        {
            canvas.DrawPaint(paint);
            return;
        }

        var place = new PixelRect(folder.OffsetX, folder.OffsetY, mask.Width, mask.Height);
        var part = place.Intersect(rect);
        var target = SKRect.Create(part.X - rect.X, part.Y - rect.Y, part.Width, part.Height);
        canvas.Save();
        canvas.ClipRect(target, SKClipOperation.Difference);
        var color = paint.Color;
        paint.Color = color.WithAlpha((byte)(((color.Alpha * mask.Around) + 127) / 255));
        canvas.DrawPaint(paint);
        paint.Color = color;
        canvas.Restore();
        if (part.IsEmpty)
        {
            return;
        }

        fixed (byte* coverage = mask.Coverage)
        {
            using var image = SKImage.FromPixels(new SKImageInfo(mask.Width, mask.Height, SKColorType.Alpha8, SKAlphaType.Premul), (IntPtr)coverage, mask.Width);
            canvas.DrawImage(image, SKRect.Create(part.X - place.X, part.Y - place.Y, part.Width, part.Height), target, Nearest, paint);
            canvas.Flush();
        }
    }

    /// <summary>Leaves only what the mask shows of what was drawn on <paramref name="target"/>.</summary>
    private static unsafe void DrawMask(LayerMask mask, SKRect source, SKRect target, SKCanvas canvas)
    {
        fixed (byte* coverage = mask.Coverage)
        {
            using var image = SKImage.FromPixels(new SKImageInfo(mask.Width, mask.Height, SKColorType.Alpha8, SKAlphaType.Premul), (IntPtr)coverage, mask.Width);
            using var paint = new SKPaint { BlendMode = SKBlendMode.DstIn };
            canvas.DrawImage(image, source, target, Nearest, paint);
        }
    }

    /// <summary>Composite of every visible layer as a new buffer.</summary>
    public static PixelBuffer Flatten(IReadOnlyList<LayerState> layers, int width, int height) => Flatten(layers, new PixelRect(0, 0, width, height));

    /// <summary>The part inside <paramref name="rect"/>, which can be beyond the canvas.</summary>
    public static PixelBuffer Flatten(IReadOnlyList<LayerState> layers, PixelRect rect)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var result = PixelBuffer.Empty(rect.Width, rect.Height);
        var painted = Painted(layers).Intersect(rect);
        if (painted.IsEmpty)
        {
            return result;
        }

        result.MarkPainted(painted with { X = painted.X - rect.X, Y = painted.Y - rect.Y });
        using var pinned = new PinnedPixels(result);
        Parallel.For(0, (painted.Height + BandHeight - 1) / BandHeight, band =>
        {
            var y = painted.Y + (band * BandHeight);
            var part = painted with { Y = y, Height = Math.Min(BandHeight, painted.Bottom - y) };
            var start = ((part.Y - rect.Y) * result.Stride) + ((part.X - rect.X) * PixelBuffer.BytesPerPixel);
            using var surface = SKSurface.Create(PinnedPixels.Layout.WithSize(part.Width, part.Height), pinned.Address + start, result.Stride);
            Composite(layers, part, surface.Canvas);
            surface.Flush();
        });
        return result;
    }

    /// <summary>Where the layers can have something.</summary>
    private static PixelRect Painted(IEnumerable<LayerState> layers) => layers.Where(l => !l.IsNothing).Aggregate(PixelRect.Empty, (area, layer) => area.Union(layer switch
    {
        FolderState folder => Painted(folder.Children),
        { Effects: not null } => LayerEffectsRenderer.Bounds(layer),
        { Pixels.Painted: { IsEmpty: false } painted } => painted with { X = painted.X + layer.OffsetX, Y = painted.Y + layer.OffsetY },
        _ => PixelRect.Empty,
    }));

    /// <summary>
    /// <paramref name="lower"/> with <paramref name="upper"/> blended on top using the upper layer's mode and opacity.
    /// The opacity of a Normal lower layer goes into the pixels, so it does not fade the upper one too;
    /// another blend mode needs its backdrop, so it stays on the merged layer with its opacity.
    /// What either of them hides is lost, and their shadows and outlines become pixels.
    /// </summary>
    public static RasterLayer MergeDown(RasterLayer upper, RasterLayer lower)
    {
        ArgumentNullException.ThrowIfNull(upper);
        ArgumentNullException.ThrowIfNull(lower);
        var bakes = lower.BlendMode == BlendMode.Normal;
        LayerState[] layers =
        [
            .. LayerPieces.States(lower).Select(s => s with { IsVisible = true, BlendMode = BlendMode.Normal, Opacity = bakes ? lower.Opacity : 1 }),
            .. LayerPieces.States(upper),
        ];
        var merged = LayerPieces.Bake(lower, layers, lower.Pixels.Width, lower.Pixels.Height);
        merged.Opacity = bakes ? 1 : lower.Opacity;
        merged.Effects = null;
        return merged;
    }
}
