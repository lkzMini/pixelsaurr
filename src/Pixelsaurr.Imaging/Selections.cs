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

/// <summary>Builds <see cref="RasterSelection"/>s from vector shapes (rectangle, ellipse, lasso) with Skia path booleans.</summary>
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

    /// <summary>Combines <paramref name="shape"/> with the current selection; null when the result selects nothing.</summary>
    public static RasterSelection? Combine(RasterSelection? current, SKPath shape, SelectionMode mode, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(shape);
        using var existing = ToPath(current);
        using var result = mode switch
        {
            SelectionMode.Replace => new SKPath(shape),
            SelectionMode.Add => existing.Op(shape, SKPathOp.Union),
            SelectionMode.Subtract => existing.Op(shape, SKPathOp.Difference),
            SelectionMode.Intersect => existing.Op(shape, SKPathOp.Intersect),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        } ?? new SKPath();
        return FromPath(result, width, height);
    }

    public static RasterSelection All(int width, int height)
    {
        using var path = Rectangle(0, 0, width, height);
        return FromPath(path, width, height)!;
    }

    public static RasterSelection? Invert(RasterSelection? selection, int width, int height)
    {
        using var all = Rectangle(0, 0, width, height);
        using var current = ToPath(selection);
        using var inverted = all.Op(current, SKPathOp.Difference) ?? new SKPath();
        return FromPath(inverted, width, height);
    }

    public static RasterSelection? Translate(RasterSelection selection, int dx, int dy, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(selection);
        using var path = ToPath(selection);
        path.Offset(dx, dy);
        return FromPath(path, width, height);
    }

    /// <summary>The selection after the whole image went through <paramref name="matrix"/> (rotate, flip, resize…).</summary>
    public static RasterSelection? Transform(RasterSelection? selection, SKMatrix matrix, int width, int height)
    {
        using var path = ToPath(selection);
        path.Transform(matrix);
        return FromPath(path, width, height);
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
        return bounds.IsEmpty ? null : new RasterSelection(width, height, mask, bounds, path.ToSvgPathData());
    }

    private static SKRect Normalize(double x0, double y0, double x1, double y1) =>
        new((float)Math.Min(x0, x1), (float)Math.Min(y0, y1), (float)Math.Max(x0, x1), (float)Math.Max(y0, y1));
}
