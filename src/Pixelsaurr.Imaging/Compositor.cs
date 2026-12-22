using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>Immutable view of a layer for compositing on another thread. The offset previews a move.</summary>
/// <param name="Outside">What the layer has beyond the canvas, only when it has effects: its shadow can fall inside.</param>
public sealed record LayerState(PixelBuffer Pixels, bool IsVisible, double Opacity, BlendMode BlendMode, int OffsetX = 0, int OffsetY = 0,
    LayerMask? Mask = null, LayerEffects? Effects = null, IReadOnlyList<LayerPiece>? Outside = null)
{
    public static LayerState Of(RasterLayer layer) => new(layer.Pixels, layer.IsVisible, layer.Opacity, layer.BlendMode,
        Mask: layer.IsMaskOn ? layer.Mask : null, Effects: layer.Effects,
        Outside: layer.Effects is null ? null : [.. layer.Outside.Select(p => layer.IsMaskOn ? p : p with { Mask = null })]);
}

/// <summary>
/// Layer compositing with Skia's separable blend modes, all in premultiplied alpha
/// (W3C Compositing and Blending formulas; see DECISIONS D-015).
/// </summary>
public static class Compositor
{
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
        using var paint = new SKPaint();
        foreach (var layer in layers)
        {
            if (!layer.IsVisible || layer.Opacity <= 0)
            {
                continue;
            }

            paint.BlendMode = ToSkia(layer.BlendMode);
            paint.Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(layer.Opacity, 0, 1) * 255));
            if (layer.Effects is not null)
            {
                foreach (var (tile, x, y) in LayerEffectsRenderer.Render(layer, rect))
                {
                    canvas.DrawImage(tile, x - rect.X, y - rect.Y, Nearest, paint);
                }

                continue;
            }

            var area = new PixelRect(rect.X - layer.OffsetX, rect.Y - layer.OffsetY, rect.Width, rect.Height)
                .Intersect(new PixelRect(0, 0, layer.Pixels.Width, layer.Pixels.Height));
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
        var result = new PixelBuffer(rect.Width, rect.Height);
        using var pinned = new PinnedPixels(result);
        using var surface = pinned.CreateSurface();
        Composite(layers, rect, surface.Canvas);
        surface.Flush();
        return result;
    }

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
