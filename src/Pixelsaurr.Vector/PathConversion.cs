using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

/// <summary>Converts between <see cref="PathGeometry"/> (cubic Bézier nodes) and <see cref="SKPath"/>.</summary>
public static class PathConversion
{
    public static SKPath ToSkia(PathGeometry geometry)
    {
        var path = new SKPath { FillType = geometry.FillRule == FillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding };
        foreach (var figure in geometry.Figures)
        {
            AddFigure(path, figure);
        }

        return path;
    }

    public static void AddFigure(SKPath path, PathFigure figure)
    {
        var nodes = figure.Nodes;
        if (nodes.Count == 0)
        {
            return;
        }

        path.MoveTo(nodes[0].Anchor.ToSkia());
        for (var i = 1; i < nodes.Count; i++)
        {
            Segment(path, nodes[i - 1], nodes[i]);
        }

        if (figure.IsClosed)
        {
            if (nodes.Count > 1 && (nodes[^1].HasOut || nodes[0].HasIn))
            {
                Segment(path, nodes[^1], nodes[0]);
            }

            path.Close();
        }
    }

    private static void Segment(SKPath path, PathNode from, PathNode to)
    {
        if (!from.HasOut && !to.HasIn)
        {
            path.LineTo(to.Anchor.ToSkia());
        }
        else
        {
            path.CubicTo(from.Out.ToSkia(), to.In.ToSkia(), to.Anchor.ToSkia());
        }
    }

    /// <summary>Conic weight of a 90° circular arc; arcs up to that wide become one cubic (error ≈ 0.03 % of the radius).</summary>
    private const float ArcWeight = 0.7071f;

    /// <summary>
    /// Reads any Skia path as cubic nodes: lines stay corners, quadratics are raised to cubics exactly and conics
    /// (arcs) become one cubic each when they span up to 90° (wider ones go through quadratics), so curves survive
    /// booleans and SVG import as curves, with few nodes.
    /// </summary>
    public static PathGeometry FromSkia(SKPath path)
    {
        var figures = new List<PathFigure>();
        List<PathNode>? nodes = null;
        var closed = false;

        void Flush()
        {
            if (nodes is { Count: > 0 })
            {
                if (closed && nodes.Count > 1 && nodes[^1].Anchor == nodes[0].Anchor)
                {
                    var last = nodes[^1];
                    nodes[0] = nodes[0] with { In = last.In };
                    nodes.RemoveAt(nodes.Count - 1);
                }

                figures.Add(new PathFigure(nodes.Select(Classify).ToList(), closed));
            }

            nodes = null;
            closed = false;
        }

        void SetOut(Point2 control) => nodes![^1] = nodes[^1] with { Out = control };

        using var iterator = path.CreateRawIterator();
        var points = new SKPoint[4];
        SKPathVerb verb;
        while ((verb = iterator.Next(points)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    Flush();
                    nodes = [PathNode.Corner(points[0].ToPoint())];
                    break;
                case SKPathVerb.Line:
                    nodes ??= [PathNode.Corner(points[0].ToPoint())];
                    nodes.Add(PathNode.Corner(points[1].ToPoint()));
                    break;
                case SKPathVerb.Quad:
                    nodes ??= [PathNode.Corner(points[0].ToPoint())];
                    AddQuad(points[0].ToPoint(), points[1].ToPoint(), points[2].ToPoint());
                    break;
                case SKPathVerb.Conic:
                    nodes ??= [PathNode.Corner(points[0].ToPoint())];
                    var weight = iterator.ConicWeight();
                    if (weight >= ArcWeight)
                    {
                        var k = 4 * weight / (3 * (1 + weight));
                        var (c0, c1, c2) = (points[0].ToPoint(), points[1].ToPoint(), points[2].ToPoint());
                        SetOut(c0 + ((c1 - c0) * k));
                        nodes.Add(new PathNode(c2, c2 + ((c1 - c2) * k), c2));
                        break;
                    }

                    var quads = SKPath.ConvertConicToQuads(points[0], points[1], points[2], weight, 2);
                    for (var i = 0; i + 2 < quads.Length; i += 2)
                    {
                        AddQuad(quads[i].ToPoint(), quads[i + 1].ToPoint(), quads[i + 2].ToPoint());
                    }

                    break;
                case SKPathVerb.Cubic:
                    nodes ??= [PathNode.Corner(points[0].ToPoint())];
                    SetOut(points[1].ToPoint());
                    nodes.Add(new PathNode(points[3].ToPoint(), points[2].ToPoint(), points[3].ToPoint()));
                    break;
                case SKPathVerb.Close:
                    closed = true;
                    Flush();
                    break;
            }
        }

        Flush();
        return new PathGeometry(figures, path.FillType is SKPathFillType.EvenOdd or SKPathFillType.InverseEvenOdd ? FillRule.EvenOdd : FillRule.NonZero);

        void AddQuad(Point2 p0, Point2 p1, Point2 p2)
        {
            SetOut(p0 + ((p1 - p0) * (2.0 / 3)));
            nodes!.Add(new PathNode(p2, p2 + ((p1 - p2) * (2.0 / 3)), p2));
        }
    }

    /// <summary>Marks nodes whose two handles are collinear through the anchor as smooth.</summary>
    private static PathNode Classify(PathNode node)
    {
        if (!node.HasIn || !node.HasOut)
        {
            return node;
        }

        var a = node.In - node.Anchor;
        var b = node.Out - node.Anchor;
        var cross = (a.X * b.Y) - (a.Y * b.X);
        var dot = (a.X * b.X) + (a.Y * b.Y);
        return Math.Abs(cross) <= 1e-3 * a.Length * b.Length && dot < 0 ? node with { Kind = NodeKind.Smooth } : node;
    }

    /// <summary>Counts curve segments (for tests that check booleans keep curves).</summary>
    public static int CurveSegments(PathGeometry geometry) =>
        geometry.Figures.Sum(f => Enumerable.Range(1, f.Nodes.Count - 1 + (f.IsClosed ? 1 : 0))
            .Count(i => f.Nodes[(i - 1) % f.Nodes.Count].HasOut || f.Nodes[i % f.Nodes.Count].HasIn));
}
