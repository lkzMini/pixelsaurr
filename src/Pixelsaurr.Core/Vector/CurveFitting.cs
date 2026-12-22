namespace Pixelsaurr.Core.Vector;

/// <summary>
/// Turns a freehand polyline into few smooth cubic Bézier nodes (Schneider, "An Algorithm for Automatically Fitting
/// Digitized Curves", Graphics Gems 1990): fit one cubic with chord-length parameters, refine them with Newton
/// steps, and split at the worst point while the error is above the tolerance. Joins between fitted pieces share a
/// tangent, so the nodes come out smooth except at sharp turns.
/// </summary>
public static class CurveFitting
{
    /// <summary>
    /// Fits <paramref name="points"/> within <paramref name="tolerance"/> (document units). Returns at least two
    /// nodes for two distinct points, or none.
    /// </summary>
    public static List<PathNode> Fit(IReadOnlyList<Point2> points, double tolerance, bool closed = false)
    {
        var clean = Deduplicate(points, Math.Max(tolerance * 0.05, 1e-6));
        if (closed && clean.Count > 3 && Point2.Distance(clean[0], clean[^1]) > 1e-6)
        {
            clean.Add(clean[0]);
        }

        if (clean.Count < 2)
        {
            return [];
        }

        if (clean.Count == 2)
        {
            return [PathNode.Corner(clean[0]), PathNode.Corner(clean[1])];
        }

        var startTangent = closed ? Normalize(clean[1] - clean[^2]) : Normalize(clean[1] - clean[0]);
        var endTangent = closed ? Normalize(clean[^2] - clean[1]) : Normalize(clean[^2] - clean[^1]);
        var curves = new List<(Point2 P0, Point2 P1, Point2 P2, Point2 P3)>();
        FitCubic(clean, 0, clean.Count - 1, startTangent, endTangent, Math.Max(tolerance, 1e-3), curves);

        var nodes = new List<PathNode> { new(curves[0].P0, curves[0].P0, curves[0].P1) };
        for (var i = 0; i < curves.Count; i++)
        {
            var (_, _, p2, p3) = curves[i];
            var outHandle = i + 1 < curves.Count ? curves[i + 1].P1 : p3;
            nodes.Add(new PathNode(p3, p2, outHandle));
        }

        if (closed)
        {
            nodes[0] = nodes[0] with { In = nodes[^1].In };
            nodes.RemoveAt(nodes.Count - 1);
        }

        return nodes.Select(MarkSmooth).ToList();
    }

    private static PathNode MarkSmooth(PathNode node)
    {
        if (!node.HasIn || !node.HasOut)
        {
            return node;
        }

        var a = Normalize(node.Anchor - node.In);
        var b = Normalize(node.Out - node.Anchor);
        return Math.Abs((a.X * b.Y) - (a.Y * b.X)) < 1e-3 && ((a.X * b.X) + (a.Y * b.Y)) > 0 ? node with { Kind = NodeKind.Smooth } : node;
    }

    private static List<Point2> Deduplicate(IReadOnlyList<Point2> points, double epsilon)
    {
        var result = new List<Point2>(points.Count);
        foreach (var p in points)
        {
            if (result.Count == 0 || Point2.Distance(result[^1], p) > epsilon)
            {
                result.Add(p);
            }
        }

        return result;
    }

    private static void FitCubic(List<Point2> d, int first, int last, Point2 tHat1, Point2 tHat2, double error, List<(Point2, Point2, Point2, Point2)> output)
    {
        if (last - first == 1)
        {
            var dist = Point2.Distance(d[first], d[last]) / 3;
            output.Add((d[first], d[first] + (tHat1 * dist), d[last] + (tHat2 * dist), d[last]));
            return;
        }

        var u = ChordLength(d, first, last);
        var bezier = Generate(d, first, last, u, tHat1, tHat2);
        var (maxError, split) = MaxError(d, first, last, bezier, u);
        if (maxError < error)
        {
            output.Add(bezier);
            return;
        }

        if (maxError < error * 4)
        {
            for (var i = 0; i < 20; i++)
            {
                u = Reparameterize(d, first, last, u, bezier);
                bezier = Generate(d, first, last, u, tHat1, tHat2);
                (maxError, split) = MaxError(d, first, last, bezier, u);
                if (maxError < error)
                {
                    output.Add(bezier);
                    return;
                }
            }
        }

        var center = Normalize(d[split - 1] - d[split + 1]);
        FitCubic(d, first, split, tHat1, center, error, output);
        FitCubic(d, split, last, center * -1, tHat2, error, output);
    }

    private static (Point2, Point2, Point2, Point2) Generate(List<Point2> d, int first, int last, double[] u, Point2 tHat1, Point2 tHat2)
    {
        double c00 = 0, c01 = 0, c11 = 0, x0 = 0, x1 = 0;
        var p0 = d[first];
        var p3 = d[last];
        for (var i = 0; i < u.Length; i++)
        {
            var t = u[i];
            var mt = 1 - t;
            var b0 = mt * mt * mt;
            var b1 = 3 * t * mt * mt;
            var b2 = 3 * t * t * mt;
            var b3 = t * t * t;
            var a1 = tHat1 * b1;
            var a2 = tHat2 * b2;
            c00 += Dot(a1, a1);
            c01 += Dot(a1, a2);
            c11 += Dot(a2, a2);
            var tmp = d[first + i] - ((p0 * (b0 + b1)) + (p3 * (b2 + b3)));
            x0 += Dot(a1, tmp);
            x1 += Dot(a2, tmp);
        }

        var det = (c00 * c11) - (c01 * c01);
        var alphaL = Math.Abs(det) < 1e-12 ? 0 : ((x0 * c11) - (x1 * c01)) / det;
        var alphaR = Math.Abs(det) < 1e-12 ? 0 : ((c00 * x1) - (c01 * x0)) / det;
        var segLength = Point2.Distance(p0, p3);
        var epsilon = 1e-6 * segLength;
        if (alphaL < epsilon || alphaR < epsilon)
        {
            alphaL = alphaR = segLength / 3;
        }

        return (p0, p0 + (tHat1 * alphaL), p3 + (tHat2 * alphaR), p3);
    }

    private static double[] Reparameterize(List<Point2> d, int first, int last, double[] u, (Point2, Point2, Point2, Point2) bezier)
    {
        var result = new double[u.Length];
        for (var i = 0; i < u.Length; i++)
        {
            result[i] = NewtonRoot(bezier, d[first + i], u[i]);
        }

        return result;
    }

    private static double NewtonRoot((Point2 P0, Point2 P1, Point2 P2, Point2 P3) q, Point2 p, double u)
    {
        var q1 = new[] { (q.P1 - q.P0) * 3, (q.P2 - q.P1) * 3, (q.P3 - q.P2) * 3 };
        var q2 = new[] { (q1[1] - q1[0]) * 2, (q1[2] - q1[1]) * 2 };
        var qu = Evaluate(q, u);
        var mt = 1 - u;
        var q1u = (q1[0] * (mt * mt)) + (q1[1] * (2 * u * mt)) + (q1[2] * (u * u));
        var q2u = (q2[0] * mt) + (q2[1] * u);
        var diff = qu - p;
        var numerator = Dot(diff, q1u);
        var denominator = Dot(q1u, q1u) + Dot(diff, q2u);
        return Math.Abs(denominator) < 1e-12 ? u : Math.Clamp(u - (numerator / denominator), 0, 1);
    }

    private static (double, int) MaxError(List<Point2> d, int first, int last, (Point2, Point2, Point2, Point2) bezier, double[] u)
    {
        var split = (last - first + 1) / 2 + first;
        var max = 0.0;
        for (var i = first + 1; i < last; i++)
        {
            var dist = Point2.Distance(Evaluate(bezier, u[i - first]), d[i]);
            if (dist > max)
            {
                max = dist;
                split = i;
            }
        }

        return (max, Math.Clamp(split, first + 1, last - 1));
    }

    private static double[] ChordLength(List<Point2> d, int first, int last)
    {
        var u = new double[last - first + 1];
        for (var i = first + 1; i <= last; i++)
        {
            u[i - first] = u[i - first - 1] + Point2.Distance(d[i], d[i - 1]);
        }

        var total = u[^1];
        for (var i = 1; i < u.Length; i++)
        {
            u[i] = total > 0 ? u[i] / total : i / (double)(u.Length - 1);
        }

        return u;
    }

    private static Point2 Evaluate((Point2 P0, Point2 P1, Point2 P2, Point2 P3) b, double t)
    {
        var mt = 1 - t;
        return (b.P0 * (mt * mt * mt)) + (b.P1 * (3 * t * mt * mt)) + (b.P2 * (3 * t * t * mt)) + (b.P3 * (t * t * t));
    }

    private static double Dot(Point2 a, Point2 b) => (a.X * b.X) + (a.Y * b.Y);

    private static Point2 Normalize(Point2 v) => v.Length < 1e-12 ? new Point2(1, 0) : v * (1 / v.Length);
}
