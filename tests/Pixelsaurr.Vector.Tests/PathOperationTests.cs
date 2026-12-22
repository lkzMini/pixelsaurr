using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector.Tests;

public sealed class PathOperationTests
{
    private readonly VectorDocument _document = VectorDocument.CreateBlank("V", Artboard.Presets[2], "Layer 1");

    private VectorShape Add(ShapeGeometry geometry, Matrix2D transform)
    {
        var shape = new VectorShape("s", geometry, ShapeStyle.Default) { Transform = transform };
        _document.LayerAt(0).Children.Add(shape);
        return shape;
    }

    /// <summary>A closed Bézier blob (four smooth nodes), not a primitive.</summary>
    private static PathGeometry Blob(double cx, double cy, double r)
    {
        const double K = 0.5523;
        PathNode N(double x, double y, double dx, double dy) =>
            new(new Point2(cx + x, cy + y), new Point2(cx + x - dx, cy + y - dy), new Point2(cx + x + dx, cy + y + dy), NodeKind.Smooth);
        return new PathGeometry([new PathFigure([N(r, 0, 0, r * K), N(0, r, -r * K, 0), N(-r, 0, 0, -r * K), N(0, -r, r * K, 0)], true)]);
    }

    private static double Area(PathGeometry geometry)
    {
        using var path = PathConversion.ToSkia(geometry);
        var bounds = path.TightBounds;
        var inside = 0;
        const int N = 200;
        for (var i = 0; i < N; i++)
        {
            for (var j = 0; j < N; j++)
            {
                if (path.Contains((float)(bounds.Left + ((i + 0.5) * bounds.Width / N)), (float)(bounds.Top + ((j + 0.5) * bounds.Height / N))))
                {
                    inside++;
                }
            }
        }

        return bounds.Width * bounds.Height * inside / (N * N);
    }

    [Theory]
    [InlineData(BooleanKind.Union)]
    [InlineData(BooleanKind.Subtract)]
    [InlineData(BooleanKind.Intersect)]
    [InlineData(BooleanKind.Exclude)]
    public void Booleans_of_bezier_shapes_keep_curves(BooleanKind kind)
    {
        var a = Add(Blob(0, 0, 50), Matrix2D.Translation(100, 100));
        var b = Add(new EllipseGeometry(80, 80), Matrix2D.Rotation(10) * Matrix2D.Translation(130, 60));
        var result = BooleanOps.Combine([a, b], kind);
        Assert.NotNull(result);
        Assert.True(PathConversion.CurveSegments(result) >= 4, $"{kind} lost its curves");
        Assert.True(result.Figures.Sum(f => f.Nodes.Count) < 40, "the result should be a few curve nodes, not a polyline");
    }

    [Fact]
    public void Boolean_areas_add_up()
    {
        var a = Add(Blob(0, 0, 50), Matrix2D.Translation(100, 100));
        var b = Add(Blob(0, 0, 50), Matrix2D.Translation(160, 100));
        double AreaOf(BooleanKind kind) => Area(BooleanOps.Combine([a, b], kind)!);
        var union = AreaOf(BooleanKind.Union);
        var intersection = AreaOf(BooleanKind.Intersect);
        var difference = AreaOf(BooleanKind.Subtract);
        var single = Math.PI * 50 * 50;
        Assert.InRange(union + intersection, (2 * single) * 0.98, (2 * single) * 1.02);
        Assert.InRange(difference + intersection, single * 0.98, single * 1.02);
        Assert.InRange(AreaOf(BooleanKind.Exclude), (union - intersection) * 0.97, (union - intersection) * 1.03);
    }

    [Fact]
    public void Boolean_result_lives_in_the_layer_and_takes_the_right_style()
    {
        var bottom = Add(new RectangleGeometry(100, 100), Matrix2D.Translation(10, 10));
        bottom.Style = new ShapeStyle(new SolidPaint(new RgbaColor(255, 0, 0)), null);
        var top = Add(new EllipseGeometry(100, 100), Matrix2D.Translation(60, 60));
        top.Style = new ShapeStyle(new SolidPaint(new RgbaColor(0, 0, 255)), null);
        _document.LayerAt(0).Transform = Matrix2D.Translation(5, 0);
        var subtract = BooleanOps.Build(_document, [top, bottom], BooleanKind.Subtract, "r")!;
        Assert.Equal(bottom.Style, subtract.Style);
        Assert.True(subtract.Transform.IsIdentity);
        using var path = PathConversion.ToSkia((PathGeometry)subtract.Geometry);
        Assert.Equal(new SKRect(10, 10, 110, 110), path.TightBounds);
        Assert.Equal(top.Style, BooleanOps.Build(_document, [top, bottom], BooleanKind.Union, "r")!.Style);
    }

    [Fact]
    public void Converting_an_ellipse_to_a_path_keeps_it_curved_and_in_place()
    {
        var path = BooleanOps.ToPathGeometry(new EllipseGeometry(100, 50))!;
        Assert.True(PathConversion.CurveSegments(path) >= 4);
        using var skia = PathConversion.ToSkia(path);
        var b = skia.TightBounds;
        Assert.Equal(0, b.Left, 2);
        Assert.Equal(100, b.Right, 2);
        Assert.Equal(50, b.Bottom, 2);
    }

    [Fact]
    public void Inserting_a_node_keeps_the_curve_shape()
    {
        var blob = Blob(0, 0, 50);
        var (inserted, at) = PathEditing.Insert(blob, 0, 0, 0.3);
        Assert.Equal(5, inserted.Figures[0].Nodes.Count);
        Assert.Equal(NodeKind.Smooth, PathEditing.Get(inserted, at).Kind);
        using var before = PathConversion.ToSkia(blob);
        using var after = PathConversion.ToSkia(inserted);
        Assert.Equal(before.TightBounds.Left, after.TightBounds.Left, 3);
        Assert.Equal(before.TightBounds.Bottom, after.TightBounds.Bottom, 3);
        Assert.Equal(Area(blob), Area(inserted), 0);
    }

    [Fact]
    public void Moving_a_smooth_handle_turns_the_other_one_and_keeps_its_length()
    {
        var blob = Blob(0, 0, 50);
        var at = new NodeRef(0, 0);
        var before = PathEditing.Get(blob, at);
        var moved = PathEditing.Get(PathEditing.MoveHandle(blob, at, NodePart.Out, new Point2(80, 40)), at);
        Assert.Equal(new Point2(80, 40), moved.Out);
        Assert.Equal(Point2.Distance(before.In, before.Anchor), Point2.Distance(moved.In, moved.Anchor), 6);
        var a = moved.In - moved.Anchor;
        var b = moved.Out - moved.Anchor;
        Assert.Equal(0, (a.X * b.Y) - (a.Y * b.X), 6);

        var broken = PathEditing.Get(PathEditing.MoveHandle(blob, at, NodePart.Out, new Point2(80, 40), breakSmooth: true), at);
        Assert.Equal(NodeKind.Corner, broken.Kind);
        Assert.Equal(before.In, broken.In);
    }

    [Fact]
    public void Toggling_a_node_converts_between_corner_and_smooth()
    {
        var square = new PathGeometry([new PathFigure([PathNode.Corner(0, 0), PathNode.Corner(100, 0), PathNode.Corner(100, 100), PathNode.Corner(0, 100)], true)]);
        var smooth = PathEditing.ToggleSmooth(square, new NodeRef(0, 1));
        var node = PathEditing.Get(smooth, new NodeRef(0, 1));
        Assert.Equal(NodeKind.Smooth, node.Kind);
        Assert.True(node.HasIn && node.HasOut);
        var corner = PathEditing.Get(PathEditing.ToggleSmooth(smooth, new NodeRef(0, 1)), new NodeRef(0, 1));
        Assert.Equal(PathNode.Corner(100, 0), corner);
    }

    [Fact]
    public void Deleting_nodes_drops_empty_figures()
    {
        var line = new PathGeometry([new PathFigure([PathNode.Corner(0, 0), PathNode.Corner(10, 0), PathNode.Corner(20, 0)], false)]);
        Assert.Equal(2, PathEditing.Delete(line, [new NodeRef(0, 1)])!.Figures[0].Nodes.Count);
        Assert.Null(PathEditing.Delete(line, [new NodeRef(0, 0), new NodeRef(0, 1)]));
    }

    [Fact]
    public void Curve_fitting_turns_a_noisy_circle_into_few_smooth_nodes()
    {
        var random = new Random(3);
        var points = Enumerable.Range(0, 400).Select(i =>
        {
            var angle = 2 * Math.PI * i / 400;
            return new Point2((100 * Math.Cos(angle)) + random.NextDouble() - 0.5, (100 * Math.Sin(angle)) + random.NextDouble() - 0.5);
        }).ToList();
        var nodes = CurveFitting.Fit(points, 2, closed: true);
        Assert.InRange(nodes.Count, 3, 16);
        Assert.Contains(nodes, n => n.Kind == NodeKind.Smooth);
        var geometry = new PathGeometry([new PathFigure(nodes, true)]);
        Assert.InRange(Area(geometry), Math.PI * 100 * 100 * 0.97, Math.PI * 100 * 100 * 1.03);
    }

    [Fact]
    public void Curve_fitting_a_straight_stroke_gives_a_straight_segment()
    {
        var points = Enumerable.Range(0, 50).Select(i => new Point2(i * 2, i)).ToList();
        var nodes = CurveFitting.Fit(points, 1);
        Assert.Equal(2, nodes.Count);
        Assert.Equal(new Point2(0, 0), nodes[0].Anchor);
        Assert.Equal(new Point2(98, 49), nodes[^1].Anchor);
    }
}
