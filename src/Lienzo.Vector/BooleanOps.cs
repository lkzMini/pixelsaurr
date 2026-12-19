using Lienzo.Core.Documents;
using Lienzo.Core.Vector;
using SkiaSharp;

namespace Lienzo.Vector;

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
        return new VectorShape(name, local, source.Style) { Opacity = source.Opacity };
    }
}
