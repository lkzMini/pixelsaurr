using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector.Tests;

public sealed class SceneEngineTests
{
    private readonly VectorDocument _document = VectorDocument.CreateBlank("V", Artboard.Presets[2], "Layer 1");

    private VectorShape Add(ShapeGeometry geometry, ShapeStyle style, Matrix2D transform)
    {
        var shape = new VectorShape("s", geometry, style) { Transform = transform };
        _document.LayerAt(0).Children.Add(shape);
        return shape;
    }

    [Fact]
    public void Rounded_rectangle_and_star_paths_have_the_expected_shape()
    {
        Assert.Equal(new Rect2(0, 0, 100, 40), GeometryBuilder.LocalBounds(new RectangleGeometry(100, 40, 10)));
        var star = new PolygonGeometry(5, 50, IsStar: true, InnerRatio: 0.4);
        var vertices = GeometryBuilder.PolygonVertices(star);
        Assert.Equal(10, vertices.Count);
        Assert.Equal(-50, vertices[0].Y, 6);
        Assert.Equal(20, vertices[1].Length, 6);
        Assert.Equal(5, GeometryBuilder.PolygonVertices(new PolygonGeometry(5, 50)).Count);
    }

    [Fact]
    public void World_bounds_follow_the_transform()
    {
        var shape = Add(new RectangleGeometry(10, 20), ShapeStyle.Default, Matrix2D.Rotation(90) * Matrix2D.Translation(100, 0));
        var bounds = SceneQuery.WorldBounds(shape)!.Value;
        Assert.Equal(80, bounds.X, 4);
        Assert.Equal(0, bounds.Y, 4);
        Assert.Equal(20, bounds.Width, 4);
        Assert.Equal(10, bounds.Height, 4);
    }

    [Fact]
    public void Click_on_an_unfilled_shape_only_hits_its_stroke()
    {
        var outline = new ShapeStyle(null, StrokeStyle.Solid(RgbaColor.Black, 2));
        var shape = Add(new RectangleGeometry(100, 100), outline, Matrix2D.Translation(0, 0));

        Assert.Null(SceneQuery.HitTest(_document, new Point2(50, 50), 1));
        Assert.Same(shape, SceneQuery.HitTest(_document, new Point2(0.5, 50), 0));
        Assert.Same(shape, SceneQuery.HitTest(_document, new Point2(100, 50), 0));
    }

    [Fact]
    public void Thick_strokes_are_hit_over_their_full_width_and_scale_with_the_object()
    {
        var thick = new ShapeStyle(null, StrokeStyle.Solid(RgbaColor.Black, 20));
        var line = Add(new LineGeometry(new Point2(0, 0), new Point2(100, 0)), thick, Matrix2D.Translation(0, 50));

        Assert.Same(line, SceneQuery.HitTest(_document, new Point2(50, 59), 0));
        Assert.Null(SceneQuery.HitTest(_document, new Point2(50, 61), 0));

        line.Transform = Matrix2D.Scale(2, 2) * Matrix2D.Translation(0, 50);
        Assert.Same(line, SceneQuery.HitTest(_document, new Point2(50, 69), 0));
    }

    [Fact]
    public void Tolerance_reaches_thin_lines()
    {
        var hairline = new ShapeStyle(null, StrokeStyle.Solid(RgbaColor.Black, 0.5));
        var line = Add(new LineGeometry(new Point2(0, 0), new Point2(100, 0)), hairline, Matrix2D.Translation(0, 50));
        Assert.Null(SceneQuery.HitTest(_document, new Point2(50, 53), 1));
        Assert.Same(line, SceneQuery.HitTest(_document, new Point2(50, 53), 4));
    }

    [Fact]
    public void Topmost_shape_wins_and_hidden_or_locked_shapes_are_skipped()
    {
        var bottom = Add(new RectangleGeometry(100, 100), ShapeStyle.Default, Matrix2D.Identity);
        var top = Add(new EllipseGeometry(100, 100), ShapeStyle.Default, Matrix2D.Identity);
        Assert.Same(top, SceneQuery.HitTest(_document, new Point2(50, 50), 1));
        top.IsLocked = true;
        Assert.Same(bottom, SceneQuery.HitTest(_document, new Point2(50, 50), 1));
        Assert.Same(bottom, SceneQuery.HitTest(_document, new Point2(2, 2), 1));
        bottom.IsVisible = false;
        Assert.Null(SceneQuery.HitTest(_document, new Point2(2, 2), 1));
    }

    [Fact]
    public void Marquee_selects_touched_and_enclosed_shapes()
    {
        var a = Add(new RectangleGeometry(10, 10), ShapeStyle.Default, Matrix2D.Translation(0, 0));
        var b = Add(new RectangleGeometry(10, 10), ShapeStyle.Default, Matrix2D.Translation(50, 0));
        var big = Add(new EllipseGeometry(400, 400), ShapeStyle.Default, Matrix2D.Translation(-100, 200));

        var found = SceneQuery.Marquee(_document, new Rect2(-5, -5, 60, 20)).ToList();
        Assert.Contains(a, found);
        Assert.Contains(b, found);
        Assert.DoesNotContain(big, found);
        Assert.Empty(SceneQuery.Marquee(_document, new Rect2(90, 390, 10, 10)));
    }

    [Fact]
    public void Moving_box_snaps_to_object_edges_and_centers_then_to_the_grid()
    {
        var targets = new[] { new Rect2(100, 100, 50, 50) };
        var options = new SnapOptions(ToGrid: true, GridSize: 10, ToObjects: true, Tolerance: 4);

        var snap = Snapping.SnapBox(new Rect2(152, 13, 20, 20), targets, options);
        Assert.Equal(-2, snap.Dx, 9);
        Assert.Equal(-3, snap.Dy, 9);
        Assert.Contains(snap.Guides, g => g.IsVertical && g.Position == 150);

        var centered = Snapping.SnapBox(new Rect2(113, 300, 20, 20), targets, options);
        Assert.Equal(2, centered.Dx, 9);

        var off = Snapping.SnapBox(new Rect2(152, 13, 20, 20), targets, options with { ToGrid = false, ToObjects = false });
        Assert.Equal(SnapResult.None.Dx, off.Dx);
    }

    [Fact]
    public void Align_and_distribute_compute_translations()
    {
        var boxes = new[] { new Rect2(0, 0, 10, 10), new Rect2(30, 5, 20, 10), new Rect2(100, 20, 10, 30) };
        var left = Arrange.Align(boxes, AlignMode.Left, new Rect2(0, 0, 110, 50));
        Assert.Equal([0, -30, -100], left.Select(d => d.X));
        var middle = Arrange.Align(boxes, AlignMode.CenterVertical, new Rect2(0, 0, 110, 50));
        Assert.Equal([20, 15, -10], middle.Select(d => d.Y));

        var spread = Arrange.Distribute(boxes, horizontal: true);
        Assert.Equal(0, spread[0].X);
        Assert.Equal(0, spread[2].X);
        var gap = (110 - 40) / 2.0;
        Assert.Equal(10 + gap - 30, spread[1].X, 9);
    }

    [Fact]
    public void Linear_gradient_spans_the_shape_bounds()
    {
        var style = new ShapeStyle(LinearGradientPaint.Between(new RgbaColor(255, 0, 0), new RgbaColor(0, 0, 255)), null);
        Add(new RectangleGeometry(100, 10), style, Matrix2D.Translation(10, 0));
        using var bitmap = new SKBitmap(120, 10);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            new SceneRenderer(_document).Draw(canvas);
        }

        var left = bitmap.GetPixel(11, 5);
        var right = bitmap.GetPixel(108, 5);
        Assert.True(left.Red > 240 && left.Blue < 15, left.ToString());
        Assert.True(right.Blue > 240 && right.Red < 15, right.ToString());
        Assert.Equal(SKColors.White, bitmap.GetPixel(5, 5));
    }

    [Fact]
    public void Dashed_stroke_leaves_gaps_and_group_opacity_applies_once()
    {
        var dashed = new ShapeStyle(null, new StrokeStyle(new SolidPaint(RgbaColor.Black), 4, [10, 10]));
        Add(new LineGeometry(new Point2(0, 5), new Point2(100, 5)), dashed, Matrix2D.Identity);
        var group = new VectorGroup("g") { Opacity = 0.5 };
        group.Children.Add(new VectorShape("a", new RectangleGeometry(20, 20), new ShapeStyle(new SolidPaint(RgbaColor.Black), null)) { Transform = Matrix2D.Translation(0, 20) });
        group.Children.Add(new VectorShape("b", new RectangleGeometry(20, 20), new ShapeStyle(new SolidPaint(RgbaColor.Black), null)) { Transform = Matrix2D.Translation(10, 20) });
        _document.LayerAt(0).Children.Add(group);

        using var bitmap = new SKBitmap(100, 50);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            new SceneRenderer(_document).Draw(canvas);
        }

        Assert.Equal(SKColors.Black, bitmap.GetPixel(5, 5));
        Assert.Equal(SKColors.White, bitmap.GetPixel(15, 5));
        Assert.Equal(bitmap.GetPixel(5, 30), bitmap.GetPixel(15, 30));
        Assert.InRange(bitmap.GetPixel(15, 30).Red, 120, 135);
    }
}
