using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

public enum BooleanKind
{
    Union,

    /// <summary>The bottom object minus everything above it.</summary>
    Subtract,
    Intersect,

    /// <summary>Areas covered by an odd number of objects.</summary>
    Exclude,
}

/// <summary>
/// Booleans and "convert to path": these are the operations that bake the transform into the geometry. Paths are
/// combined in document space with <see cref="SKPath.Op"/>, whose output keeps cubics, quads and conics, and are read
/// back with <see cref="PathConversion.FromSkia"/>, so curves stay curves.
/// </summary>
public static class BooleanOps
{
    /// <summary>The filled outline of a shape in its parent's coordinates (text as glyph outlines).</summary>
    public static SKPath ParentPath(VectorShape shape)
    {
        var path = GeometryBuilder.CreatePath(shape.Geometry);
        path.Transform(shape.Transform.ToSkia());
        return path;
    }

    /// <summary>
    /// Combines shapes given in draw order (bottom first). Returns the result in document coordinates, or null when
    /// it is empty.
    /// </summary>
    public static PathGeometry? Combine(IReadOnlyList<VectorShape> shapes, BooleanKind kind)
    {
        if (shapes.Count < 2)
        {
            return null;
        }

        using var result = Apply(shapes.Select(SceneQuery.WorldPath).ToList(), kind);
        return result is null || result.IsEmpty ? null : PathConversion.FromSkia(result);
    }

    /// <summary>Combines Skia paths (bottom first), disposing the inputs.</summary>
    public static SKPath? Apply(List<SKPath> paths, BooleanKind kind)
    {
        if (paths.Count == 0)
        {
            return null;
        }

        var op = kind switch
        {
            BooleanKind.Union => SKPathOp.Union,
            BooleanKind.Subtract => SKPathOp.Difference,
            BooleanKind.Intersect => SKPathOp.Intersect,
            _ => SKPathOp.Xor,
        };
        var accumulator = paths[0];
        for (var i = 1; i < paths.Count; i++)
        {
            var next = accumulator.Op(paths[i], op);
            accumulator.Dispose();
            paths[i].Dispose();
            if (next is null)
            {
                for (var j = i + 1; j < paths.Count; j++)
                {
                    paths[j].Dispose();
                }

                return null;
            }

            accumulator = next;
        }

        return accumulator;
    }

    /// <summary>The shape's outline as an editable path in the same local space (its transform is kept).</summary>
    public static PathGeometry? ToPathGeometry(ShapeGeometry geometry)
    {
        if (geometry is PathGeometry path)
        {
            return path;
        }

        if (geometry is ImageGeometry)
        {
            return null;
        }

        var result = PathConversion.FromSkia(GeometryBuilder.Path(geometry));
        return result.Figures.Count == 0 ? null : result;
    }

    /// <summary>
    /// Replaces the shapes with one path: the bottom shape's style for subtraction (what is left is that shape),
    /// the top shape's style otherwise, as in most illustration tools.
    /// </summary>
    public static VectorShape? Build(VectorDocument document, IReadOnlyList<VectorShape> shapes, BooleanKind kind, string name)
    {
        var ordered = SceneOperations.InDrawOrder(document, shapes).OfType<VectorShape>().ToList();
        if (Combine(ordered, kind) is not { } world)
        {
            return null;
        }

        var target = ordered[0].Parent ?? document.Root;
        var local = PathEditing.Transform(world, target.WorldTransform.Invert());
        var source = kind == BooleanKind.Subtract ? ordered[0] : ordered[^1];
        var scale = source.WorldTransform.UniformScale / target.WorldTransform.UniformScale;
        return new VectorShape(name, local, source.Style with { Stroke = source.Style.Stroke?.Scaled(scale) }) { Opacity = source.Opacity };
    }

    /// <summary>
    /// Turns the shape into a path and, when that does not change how it looks, bakes its transform into the nodes:
    /// a stroke stretched more in one direction, or a gradient that is rotated, can only be drawn with the transform.
    /// </summary>
    public static bool ConvertToPath(VectorShape shape)
    {
        if (ToPathGeometry(shape.Geometry) is not { } path)
        {
            return false;
        }

        shape.Geometry = path;
        if (CanBakeTransform(shape))
        {
            shape.Geometry = PathEditing.Transform(path, shape.Transform);
            shape.Style = shape.Style with { Stroke = shape.Style.Stroke?.Scaled(shape.Transform.UniformScale) };
            shape.Transform = Matrix2D.Identity;
        }

        return true;
    }

    /// <summary>Whether <see cref="ConvertToPath"/> would change anything.</summary>
    public static bool CanConvertToPath(VectorShape shape) =>
        shape.Geometry is not (ImageGeometry or PathGeometry) || (shape.Geometry is PathGeometry && !shape.Transform.IsIdentity && CanBakeTransform(shape));

    /// <summary>Whether the shape covers an area that can be joined to or cut from others.</summary>
    public static bool HasArea(VectorShape shape) => shape.Geometry switch
    {
        ImageGeometry => false,
        PathGeometry path => path.Figures.Any(f => f.IsClosed) || (path.CanFill && shape.Style.Fill is not null),
        var geometry => geometry.CanFill,
    };

    private static bool CanBakeTransform(VectorShape shape)
    {
        var m = shape.Transform;
        var tolerance = 1e-6 * Math.Max(1, m.UniformScale);
        var evenly = Math.Abs((m.A * m.A) + (m.B * m.B) - (m.C * m.C) - (m.D * m.D)) < tolerance && Math.Abs((m.A * m.C) + (m.B * m.D)) < tolerance;
        var upright = Math.Abs(m.B) < tolerance && Math.Abs(m.C) < tolerance && m.A > 0 && m.D > 0;
        var hasGradient = shape.Style.Fill is GradientPaint || shape.Style.Stroke?.Paint is GradientPaint;
        return (evenly || shape.Style.Stroke is null) && (upright || !hasGradient);
    }
}
