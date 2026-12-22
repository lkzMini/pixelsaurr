namespace Pixelsaurr.Core.Vector;

/// <summary>Address of a node inside a <see cref="PathGeometry"/>.</summary>
public readonly record struct NodeRef(int Figure, int Node);

public enum NodePart
{
    Anchor,
    In,
    Out,
}

/// <summary>
/// Pure node edits on <see cref="PathGeometry"/> in the shape's local coordinates. Every edit returns a new
/// geometry, so a drag can restart from the geometry captured at press time and stay one undo step.
/// </summary>
public static class PathEditing
{
    public static PathNode Get(PathGeometry path, NodeRef at) => path.Figures[at.Figure].Nodes[at.Node];

    public static IEnumerable<NodeRef> AllNodes(PathGeometry path) =>
        path.Figures.SelectMany((f, fi) => Enumerable.Range(0, f.Nodes.Count).Select(ni => new NodeRef(fi, ni)));

    public static PathGeometry Replace(PathGeometry path, NodeRef at, PathNode node)
    {
        var figures = path.Figures.ToList();
        var nodes = figures[at.Figure].Nodes.ToList();
        nodes[at.Node] = node;
        figures[at.Figure] = figures[at.Figure] with { Nodes = nodes };
        return path with { Figures = figures };
    }

    /// <summary>Moves anchors by <paramref name="delta"/>; their handles travel with them.</summary>
    public static PathGeometry MoveAnchors(PathGeometry path, IEnumerable<NodeRef> nodes, Point2 delta)
    {
        foreach (var at in nodes.Distinct())
        {
            var n = Get(path, at);
            path = Replace(path, at, new PathNode(n.Anchor + delta, n.In + delta, n.Out + delta, n.Kind));
        }

        return path;
    }

    /// <summary>
    /// Puts one handle at <paramref name="position"/>. On a smooth node the opposite handle turns to stay collinear
    /// and keeps its own length; <paramref name="breakSmooth"/> (Alt) turns the node into a corner instead.
    /// </summary>
    public static PathGeometry MoveHandle(PathGeometry path, NodeRef at, NodePart part, Point2 position, bool breakSmooth = false)
    {
        var n = Get(path, at);
        if (part == NodePart.Anchor)
        {
            return MoveAnchors(path, [at], position - n.Anchor);
        }

        var kind = breakSmooth ? NodeKind.Corner : n.Kind;
        var moved = part == NodePart.In ? n with { In = position, Kind = kind } : n with { Out = position, Kind = kind };
        if (kind == NodeKind.Smooth)
        {
            var other = part == NodePart.In ? n.Out : n.In;
            var length = Point2.Distance(other, n.Anchor);
            var direction = n.Anchor - position;
            if (direction.Length > 1e-9 && length > 1e-9)
            {
                var mirrored = n.Anchor + (direction * (length / direction.Length));
                moved = part == NodePart.In ? moved with { Out = mirrored } : moved with { In = mirrored };
            }
        }

        return Replace(path, at, moved);
    }

    /// <summary>
    /// Pulls symmetric handles out of an anchor (pen click-drag, Alt-drag on an anchor): Out follows the pointer
    /// and In mirrors it, making the node smooth.
    /// </summary>
    public static PathNode PullHandles(PathNode node, Point2 outHandle) =>
        Point2.Distance(outHandle, node.Anchor) < 1e-9
            ? PathNode.Corner(node.Anchor)
            : node with { Out = outHandle, In = node.Anchor - (outHandle - node.Anchor), Kind = NodeKind.Smooth };

    /// <summary>
    /// Corner → smooth gets handles parallel to its neighbours' chord (a third of the distance to each);
    /// smooth → corner drops both handles.
    /// </summary>
    public static PathGeometry ToggleSmooth(PathGeometry path, NodeRef at)
    {
        var figure = path.Figures[at.Figure];
        var n = figure.Nodes[at.Node];
        if (n.Kind == NodeKind.Smooth || n.HasIn || n.HasOut)
        {
            return Replace(path, at, PathNode.Corner(n.Anchor));
        }

        var count = figure.Nodes.Count;
        var hasPrev = figure.IsClosed || at.Node > 0;
        var hasNext = figure.IsClosed || at.Node < count - 1;
        var prev = hasPrev ? figure.Nodes[(at.Node - 1 + count) % count].Anchor : n.Anchor;
        var next = hasNext ? figure.Nodes[(at.Node + 1) % count].Anchor : n.Anchor;
        var chord = next - prev;
        if (chord.Length < 1e-9)
        {
            return path;
        }

        var unit = chord * (1 / chord.Length);
        var inLength = hasPrev ? Point2.Distance(prev, n.Anchor) / 3 : Point2.Distance(next, n.Anchor) / 3;
        var outLength = hasNext ? Point2.Distance(next, n.Anchor) / 3 : inLength;
        return Replace(path, at, new PathNode(n.Anchor, n.Anchor - (unit * inLength), n.Anchor + (unit * outLength), NodeKind.Smooth));
    }

    /// <summary>Removes nodes; figures left with fewer than two nodes disappear. Returns null if nothing is left.</summary>
    public static PathGeometry? Delete(PathGeometry path, IEnumerable<NodeRef> nodes)
    {
        var doomed = nodes.ToHashSet();
        var figures = new List<PathFigure>();
        for (var fi = 0; fi < path.Figures.Count; fi++)
        {
            var figure = path.Figures[fi];
            var kept = figure.Nodes.Where((_, ni) => !doomed.Contains(new NodeRef(fi, ni))).ToList();
            if (kept.Count >= 2)
            {
                figures.Add(figure with { Nodes = kept, IsClosed = figure.IsClosed && kept.Count >= 3 });
            }
        }

        return figures.Count == 0 ? null : path with { Figures = figures };
    }

    /// <summary>Point on the segment that starts at node <paramref name="segment"/> (cubic Bézier, t in 0..1).</summary>
    public static Point2 PointOnSegment(PathFigure figure, int segment, double t)
    {
        var (p0, p1, p2, p3) = Segment(figure, segment);
        var a = Point2.Lerp(p0, p1, t);
        var b = Point2.Lerp(p1, p2, t);
        var c = Point2.Lerp(p2, p3, t);
        return Point2.Lerp(Point2.Lerp(a, b, t), Point2.Lerp(b, c, t), t);
    }

    public static int SegmentCount(PathFigure figure) => figure.IsClosed ? figure.Nodes.Count : figure.Nodes.Count - 1;

    public static (Point2 P0, Point2 P1, Point2 P2, Point2 P3) Segment(PathFigure figure, int segment)
    {
        var from = figure.Nodes[segment];
        var to = figure.Nodes[(segment + 1) % figure.Nodes.Count];
        return (from.Anchor, from.Out, to.In, to.Anchor);
    }

    /// <summary>
    /// Splits a segment at <paramref name="t"/> with de Casteljau, so the curve keeps its exact shape and gains a
    /// smooth node there. Returns the new geometry and the new node's address.
    /// </summary>
    public static (PathGeometry Path, NodeRef Node) Insert(PathGeometry path, int figureIndex, int segment, double t)
    {
        var figure = path.Figures[figureIndex];
        var (p0, p1, p2, p3) = Segment(figure, segment);
        var a = Point2.Lerp(p0, p1, t);
        var b = Point2.Lerp(p1, p2, t);
        var c = Point2.Lerp(p2, p3, t);
        var d = Point2.Lerp(a, b, t);
        var e = Point2.Lerp(b, c, t);
        var anchor = Point2.Lerp(d, e, t);
        var nodes = figure.Nodes.ToList();
        var nextIndex = (segment + 1) % nodes.Count;
        var isCurve = nodes[segment].HasOut || nodes[nextIndex].HasIn;
        nodes[segment] = nodes[segment] with { Out = isCurve ? a : nodes[segment].Anchor };
        nodes[nextIndex] = nodes[nextIndex] with { In = isCurve ? c : nodes[nextIndex].Anchor };
        var inserted = isCurve ? new PathNode(anchor, d, e, NodeKind.Smooth) : PathNode.Corner(anchor);
        nodes.Insert(segment + 1, inserted);
        var figures = path.Figures.ToList();
        figures[figureIndex] = figure with { Nodes = nodes };
        return (path with { Figures = figures }, new NodeRef(figureIndex, segment + 1));
    }

    /// <summary>Nearest point on any segment: figure, segment, parameter and distance (sampled, then refined).</summary>
    public static (int Figure, int Segment, double T, double Distance)? Nearest(PathGeometry path, Point2 point)
    {
        (int, int, double, double)? best = null;
        for (var fi = 0; fi < path.Figures.Count; fi++)
        {
            var figure = path.Figures[fi];
            for (var s = 0; s < SegmentCount(figure); s++)
            {
                const int Samples = 32;
                var bestT = 0.0;
                var bestD = double.MaxValue;
                for (var i = 0; i <= Samples; i++)
                {
                    var t = i / (double)Samples;
                    var d = Point2.Distance(PointOnSegment(figure, s, t), point);
                    if (d < bestD)
                    {
                        (bestT, bestD) = (t, d);
                    }
                }

                for (var step = 0.5 / Samples; step > 1e-5; step /= 2)
                {
                    foreach (var t in new[] { Math.Max(0, bestT - step), Math.Min(1, bestT + step) })
                    {
                        var d = Point2.Distance(PointOnSegment(figure, s, t), point);
                        if (d < bestD)
                        {
                            (bestT, bestD) = (t, d);
                        }
                    }
                }

                if (best is null || bestD < best.Value.Item4)
                {
                    best = (fi, s, bestT, bestD);
                }
            }
        }

        return best;
    }

    /// <summary>The same path with every point mapped through <paramref name="matrix"/> (used to bake transforms).</summary>
    public static PathGeometry Transform(PathGeometry path, Matrix2D matrix) => path with
    {
        Figures = path.Figures.Select(f => f with
        {
            Nodes = f.Nodes.Select(n => new PathNode(matrix.Transform(n.Anchor), matrix.Transform(n.In), matrix.Transform(n.Out), n.Kind)).ToList(),
        }).ToList(),
    };
}
