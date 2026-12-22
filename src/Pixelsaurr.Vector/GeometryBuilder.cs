using System.Runtime.CompilerServices;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

/// <summary>
/// Builds the local-space <see cref="SKPath"/> of a geometry. Geometry records are immutable, so the result is
/// cached per record instance; callers must not modify or dispose the returned path.
/// </summary>
public static class GeometryBuilder
{
    private static readonly ConditionalWeakTable<ShapeGeometry, SKPath> Cache = new();

    public static SKPath Path(ShapeGeometry geometry) => Cache.GetValue(geometry, Build);

    /// <summary>A new path the caller owns (for booleans, conversion and export).</summary>
    public static SKPath CreatePath(ShapeGeometry geometry) => new(Path(geometry));

    public static Rect2 LocalBounds(ShapeGeometry geometry) => geometry switch
    {
        RectangleGeometry r => new Rect2(0, 0, r.Width, r.Height),
        EllipseGeometry e => new Rect2(0, 0, e.Width, e.Height),
        ImageGeometry i => new Rect2(0, 0, i.Width, i.Height),
        _ => Bounds.GetValue(geometry, g => new StrongBox<Rect2>(Path(g).TightBounds.ToRect())).Value,
    };

    private static readonly ConditionalWeakTable<ShapeGeometry, StrongBox<Rect2>> Bounds = new();

    private static SKPath Build(ShapeGeometry geometry)
    {
        var path = new SKPath();
        switch (geometry)
        {
            case RectangleGeometry r:
                var radius = (float)Math.Clamp(r.CornerRadius, 0, Math.Min(Math.Abs(r.Width), Math.Abs(r.Height)) / 2);
                var rect = SKRect.Create(0, 0, (float)r.Width, (float)r.Height).Standardized;
                if (radius > 0)
                {
                    path.AddRoundRect(rect, radius, radius);
                }
                else
                {
                    path.AddRect(rect);
                }

                break;
            case EllipseGeometry e:
                path.AddOval(SKRect.Create(0, 0, (float)e.Width, (float)e.Height).Standardized);
                break;
            case LineGeometry l:
                path.MoveTo(l.Start.ToSkia());
                path.LineTo(l.End.ToSkia());
                break;
            case PolygonGeometry p:
                AddPolygon(path, p);
                break;
            case PathGeometry g:
                path.Dispose();
                return PathConversion.ToSkia(g);
            case TextGeometry t:
                TextLayout.AddText(path, t);
                break;
            case ImageGeometry i:
                path.AddRect(SKRect.Create(0, 0, (float)i.Width, (float)i.Height));
                break;
        }

        return path;
    }

    public static IReadOnlyList<Point2> PolygonVertices(PolygonGeometry polygon)
    {
        var count = Math.Max(3, polygon.Points) * (polygon.IsStar ? 2 : 1);
        var vertices = new Point2[count];
        for (var i = 0; i < count; i++)
        {
            var radius = polygon.IsStar && i % 2 == 1 ? polygon.Radius * polygon.InnerRatio : polygon.Radius;
            var angle = (-Math.PI / 2) + (2 * Math.PI * i / count);
            vertices[i] = new Point2(radius * Math.Cos(angle), radius * Math.Sin(angle));
        }

        return vertices;
    }

    private static void AddPolygon(SKPath path, PolygonGeometry polygon)
    {
        var vertices = PolygonVertices(polygon);
        path.MoveTo(vertices[0].ToSkia());
        foreach (var vertex in vertices.Skip(1))
        {
            path.LineTo(vertex.ToSkia());
        }

        path.Close();
    }
}
