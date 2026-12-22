using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

/// <summary>Bounds, hit testing and marquee queries in document coordinates.</summary>
public static class SceneQuery
{
    /// <summary>The shape's path in document coordinates (caller disposes).</summary>
    public static SKPath WorldPath(VectorShape shape)
    {
        var path = GeometryBuilder.CreatePath(shape.Geometry);
        path.Transform(shape.WorldTransform.ToSkia());
        return path;
    }

    /// <summary>Geometric bounds in document coordinates (stroke not included), or null for an empty group.</summary>
    public static Rect2? WorldBounds(VectorNode node) => Bounds(node, node.ParentWorldTransform);

    /// <summary>Bounds of the node after applying <paramref name="parent"/> on top of its own transform.</summary>
    public static Rect2? Bounds(VectorNode node, Matrix2D parent)
    {
        var matrix = node.Transform * parent;
        switch (node)
        {
            case VectorShape shape when shape.Geometry is RectangleGeometry { CornerRadius: 0 } or ImageGeometry:
                return matrix.TransformBounds(GeometryBuilder.LocalBounds(shape.Geometry));
            case VectorShape shape:
                using (var path = GeometryBuilder.CreatePath(shape.Geometry))
                {
                    path.Transform(matrix.ToSkia());
                    return path.TightBounds.ToRect();
                }

            case VectorGroup group:
                return Rect2.UnionAll(group.Children.Where(c => c.IsVisible).Select(c => Bounds(c, matrix)).OfType<Rect2>());
            default:
                return null;
        }
    }

    public static Rect2? SelectionBounds(IEnumerable<VectorNode> nodes) => Rect2.UnionAll(nodes.Select(WorldBounds).OfType<Rect2>());

    /// <summary>
    /// Topmost visible, unlocked shape under <paramref name="point"/>. Fill counts only if the shape has one; strokes
    /// count with their real width; <paramref name="tolerance"/> (document units, i.e. screen pixels / zoom) is added
    /// around both, so thin lines and unfilled shapes stay clickable at any zoom.
    /// </summary>
    public static VectorShape? HitTest(VectorDocument document, Point2 point, double tolerance)
    {
        for (var i = document.Layers.Count - 1; i >= 0; i--)
        {
            if (HitTest(document.Layers[i], point, tolerance) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private static VectorShape? HitTest(VectorNode node, Point2 point, double tolerance)
    {
        if (!node.IsVisible || node.IsLocked)
        {
            return null;
        }

        if (node is VectorGroup group)
        {
            for (var i = group.Children.Count - 1; i >= 0; i--)
            {
                if (HitTest(group.Children[i], point, tolerance) is { } hit)
                {
                    return hit;
                }
            }

            return null;
        }

        var shape = (VectorShape)node;
        var bounds = WorldBounds(shape);
        var strokeReach = (shape.Style.Stroke?.Width ?? 0) * shape.WorldTransform.UniformScale;
        if (bounds is not { } b || !b.Inflate(tolerance + strokeReach).Contains(point))
        {
            return null;
        }

        return Hits(shape, point, tolerance) ? shape : null;
    }

    public static bool Hits(VectorShape shape, Point2 point, double tolerance)
    {
        var p = point.ToSkia();
        if (shape.Geometry is TextGeometry or ImageGeometry)
        {
            return WorldBounds(shape) is { } box && box.Inflate(tolerance).Contains(point);
        }

        using var world = WorldPath(shape);
        var hasFill = shape.Style.Fill is not null && shape.Geometry.CanFill;
        if (hasFill && world.Contains(p.X, p.Y))
        {
            return true;
        }

        if (shape.Style.Stroke is { Width: > 0 } stroke)
        {
            using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)stroke.Width, StrokeCap = stroke.Cap.ToSkia(), StrokeJoin = stroke.Join.ToSkia() };
            using var outline = new SKPath();
            paint.GetFillPath(GeometryBuilder.Path(shape.Geometry), outline);
            outline.Transform(shape.WorldTransform.ToSkia());
            if (outline.Contains(p.X, p.Y) || Near(outline, p, tolerance))
            {
                return true;
            }
        }

        return Near(world, p, tolerance);
    }

    private static bool Near(SKPath path, SKPoint point, double tolerance)
    {
        if (tolerance <= 0)
        {
            return false;
        }

        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)(2 * tolerance), StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var band = new SKPath();
        paint.GetFillPath(path, band);
        return band.Contains(point.X, point.Y);
    }

    /// <summary>Visible, unlocked shapes whose outline the marquee touches or that lie inside it.</summary>
    public static IEnumerable<VectorShape> Marquee(VectorDocument document, Rect2 area)
    {
        foreach (var shape in document.AllNodes().OfType<VectorShape>())
        {
            if (!shape.IsEffectivelyVisible || shape.IsEffectivelyLocked || WorldBounds(shape) is not { } bounds || !area.Intersects(bounds))
            {
                continue;
            }

            if (area.Contains(bounds) || shape.Geometry is TextGeometry or ImageGeometry)
            {
                yield return shape;
                continue;
            }

            using var world = WorldPath(shape);
            if (Touches(world, area))
            {
                yield return shape;
            }
        }
    }

    private static bool Touches(SKPath outline, Rect2 area)
    {
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.01f };
        using var thin = new SKPath();
        paint.GetFillPath(outline, thin);
        using var rect = new SKPath();
        rect.AddRect(area.ToSkia());
        using var hit = rect.Op(thin, SKPathOp.Intersect);
        return hit is { IsEmpty: false };
    }
}
