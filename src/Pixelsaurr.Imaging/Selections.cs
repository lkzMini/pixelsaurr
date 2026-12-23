using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

public enum SelectionMode
{
    Replace,
    Add,
    Subtract,
    Intersect,
}

/// <summary>
/// Builds and combines <see cref="RasterSelection"/>s: drawn shapes (rectangle, ellipse, lasso) with Skia path booleans,
/// and what was chosen by its colour with its mask.
/// </summary>
public static class Selections
{
    public static SKPath Rectangle(double x0, double y0, double x1, double y1)
    {
        var path = new SKPath();
        path.AddRect(Normalize(x0, y0, x1, y1));
        return path;
    }

    public static SKPath Ellipse(double x0, double y0, double x1, double y1)
    {
        var path = new SKPath();
        path.AddOval(Normalize(x0, y0, x1, y1));
        return path;
    }

    public static SKPath Polygon(IReadOnlyList<SKPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var path = new SKPath();
        if (points.Count > 2)
        {
            path.AddPoly([.. points], close: true);
        }

        return path;
    }

    /// <summary>The selection's outline as a path (empty path for no selection).</summary>
    public static SKPath ToPath(RasterSelection? selection)
    {
        var path = selection is null ? new SKPath() : SKPath.ParseSvgPathData(selection.Outline) ?? new SKPath();
        path.FillType = SKPathFillType.EvenOdd;
        return path;
    }

    /// <summary>
    /// Combines <paramref name="shape"/> with the current selection; null when the result selects nothing.
    /// The edges are softened at the end, over the whole result.
    /// </summary>
    public static RasterSelection? Combine(RasterSelection? current, SKPath shape, SelectionMode mode, int width, int height, double softness = 0)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (current is { Sharp.IsShape: false } && mode != SelectionMode.Replace)
        {
            return Combine(current, FromPath(shape, width, height), mode, softness);
        }

        using var existing = ToPath(current);
        using var result = mode switch
        {
            SelectionMode.Replace => new SKPath(shape),
            SelectionMode.Add => existing.Op(shape, SKPathOp.Union),
            SelectionMode.Subtract => existing.Op(shape, SKPathOp.Difference),
            SelectionMode.Intersect => existing.Op(shape, SKPathOp.Intersect),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        } ?? new SKPath();
        return Soften(FromPath(result, width, height), softness);
    }

    /// <summary>Combines two selections of the same image by their masks.</summary>
    public static RasterSelection? Combine(RasterSelection? current, RasterSelection? added, SelectionMode mode, double softness = 0)
    {
        var (a, b) = (current?.Sharp, added?.Sharp);
        var result = mode switch
        {
            SelectionMode.Replace => b,
            SelectionMode.Add when a is null || b is null => a ?? b,
            SelectionMode.Subtract when b is null => a,
            _ when a is null || b is null => null,
            SelectionMode.Add => FromMask(MaskOps.Combine(a.Mask, b.Mask, a.Width, Math.Max), a.Width, a.Height),
            SelectionMode.Subtract => FromMask(MaskOps.Combine(a.Mask, b.Mask, a.Width, (x, y) => Math.Min(x, (byte)(255 - y))), a.Width, a.Height),
            SelectionMode.Intersect => FromMask(MaskOps.Combine(a.Mask, b.Mask, a.Width, Math.Min), a.Width, a.Height),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        return Soften(result, softness);
    }

    /// <summary>A selection from its mask, which it keeps; null when nothing is in it.</summary>
    public static RasterSelection? FromMask(byte[] mask, int width, int height)
    {
        var bounds = RasterSelection.ComputeBounds(mask, width, height);
        return bounds.IsEmpty ? null : new RasterSelection(width, height, mask, bounds, MaskOutline.Trace(mask, width, height, bounds));
    }

    /// <summary>The selection with an edge that fades out over some pixels, half inside and half outside; 0 gives the sharp one.</summary>
    public static RasterSelection? Soften(RasterSelection? selection, double softness)
    {
        if (selection?.Sharp is not { } sharp || softness <= 0)
        {
            return selection?.Sharp;
        }

        var mask = (byte[])sharp.Mask.Clone();
        var region = sharp.Bounds.Inflate((int)Math.Ceiling(softness) + 2).Intersect(new PixelRect(0, 0, sharp.Width, sharp.Height));
        MaskOps.Blur(mask, sharp.Width, region, softness / 3);
        var bounds = RasterSelection.ComputeBounds(mask, sharp.Width, sharp.Height);
        return bounds.IsEmpty ? sharp : new RasterSelection(sharp.Width, sharp.Height, mask, bounds, sharp.Outline) { Sharp = sharp, Softness = softness };
    }

    /// <summary>The selection with its edge moved outwards, or inwards when negative.</summary>
    public static RasterSelection? Grow(RasterSelection selection, int pixels)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var sharp = selection.Sharp;
        return pixels == 0 ? selection : Soften(FromMask(MaskOps.Grow(sharp.Mask, sharp.Width, pixels), sharp.Width, sharp.Height), selection.Softness);
    }

    public static RasterSelection All(int width, int height)
    {
        using var path = Rectangle(0, 0, width, height);
        return FromPath(path, width, height)!;
    }

    public static RasterSelection? Invert(RasterSelection? selection, int width, int height)
    {
        if (selection is { Sharp: { IsShape: false } sharp })
        {
            return Soften(FromMask(MaskOps.Invert(sharp.Mask, width), width, height), selection.Softness);
        }

        using var all = Rectangle(0, 0, width, height);
        using var current = ToPath(selection);
        using var inverted = all.Op(current, SKPathOp.Difference) ?? new SKPath();
        return Soften(FromPath(inverted, width, height), selection?.Softness ?? 0);
    }

    public static RasterSelection? Translate(RasterSelection selection, int dx, int dy, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return Transform(selection, SKMatrix.CreateTranslation(dx, dy), width, height);
    }

    /// <summary>The selection after the whole image went through <paramref name="matrix"/> (rotate, flip, resize…).</summary>
    public static RasterSelection? Transform(RasterSelection? selection, SKMatrix matrix, int width, int height)
    {
        if (selection is null)
        {
            return null;
        }

        if (!selection.Sharp.IsShape)
        {
            return Soften(TransformMask(selection.Sharp, matrix, width, height), selection.Softness);
        }

        using var path = ToPath(selection);
        path.Transform(matrix);
        return Soften(FromPath(path, width, height), selection.Softness);
    }

    private static unsafe RasterSelection? TransformMask(RasterSelection selection, SKMatrix matrix, int width, int height)
    {
        var mask = new byte[width * height];
        fixed (byte* from = selection.Mask)
        fixed (byte* to = mask)
        {
            using var image = SKImage.FromPixels(new SKImageInfo(selection.Width, selection.Height, SKColorType.Alpha8, SKAlphaType.Premul), (IntPtr)from, selection.Width);
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul), (IntPtr)to, width);
            using var paint = new SKPaint { Color = SKColors.Black };
            surface.Canvas.SetMatrix(matrix);
            surface.Canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear), paint);
            surface.Flush();
        }

        return FromMask(mask, width, height);
    }

    /// <summary>Rasterizes the path (antialiased) into a coverage mask clipped to the image.</summary>
    public static RasterSelection? FromPath(SKPath shape, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(shape);
        // SVG data does not carry the fill rule, so outlines are always kept as even-odd: holes stay holes.
        using var path = shape.FillType == SKPathFillType.EvenOdd ? new SKPath(shape) : shape.Simplify() ?? new SKPath(shape);
        var clip = SKRect.Create(0, 0, width, height);
        if (path.IsEmpty || !path.Bounds.IntersectsWith(clip))
        {
            return null;
        }

        var mask = new byte[width * height];
        unsafe
        {
            fixed (byte* p = mask)
            {
                using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul), (IntPtr)p, width);
                using var paint = new SKPaint { IsAntialias = true, Color = SKColors.Black };
                surface.Canvas.DrawPath(path, paint);
                surface.Flush();
            }
        }

        var bounds = RasterSelection.ComputeBounds(mask, width, height);
        return bounds.IsEmpty ? null : new RasterSelection(width, height, mask, bounds, path.ToSvgPathData()) { IsShape = true };
    }

    /// <summary>What a round brush covers along a path.</summary>
    public static RasterSelection? FromStroke(SKPath path, double diameter, int width, int height)
    {
        using var brush = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)diameter, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var covered = new SKPath();
        return brush.GetFillPath(path, covered) ? FromPath(covered, width, height) : null;
    }

    private static SKRect Normalize(double x0, double y0, double x1, double y1) =>
        new((float)Math.Min(x0, x1), (float)Math.Min(y0, y1), (float)Math.Max(x0, x1), (float)Math.Max(y0, y1));
}
