using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.Core.Tests;

public sealed class VectorSceneTests
{
    private readonly VectorDocument _document = VectorDocument.CreateBlank("V", Artboard.Presets[2], "Layer 1");

    private VectorGroup Layer => _document.LayerAt(0);

    private VectorShape AddRect(double x, double y, double w = 10, double h = 10)
    {
        var shape = new VectorShape("R", new RectangleGeometry(w, h)) { Transform = Matrix2D.Translation(x, y) };
        Layer.Children.Add(shape);
        return shape;
    }

    [Fact]
    public void Matrix_composes_in_application_order_and_inverts()
    {
        var m = Matrix2D.Scale(2, 3) * Matrix2D.Rotation(90) * Matrix2D.Translation(10, 0);
        var p = m.Transform(new Point2(1, 1));
        Assert.Equal(10 - 3, p.X, 9);
        Assert.Equal(2, p.Y, 9);
        Assert.True((m * m.Invert()).NearlyEquals(Matrix2D.Identity));
        Assert.Equal(90, Matrix2D.Rotation(90).RotationDegrees, 9);
    }

    [Fact]
    public void Group_and_ungroup_keep_objects_in_place_on_the_page()
    {
        var inner = new VectorGroup("G") { Transform = Matrix2D.Rotation(30, new Point2(50, 50)) };
        Layer.Children.Add(inner);
        var a = new VectorShape("A", new EllipseGeometry(5, 5)) { Transform = Matrix2D.Translation(40, 40) };
        inner.Children.Add(a);
        var b = AddRect(100, 0);
        var worldA = a.WorldTransform;
        var worldB = b.WorldTransform;

        var group = SceneOperations.Group(_document, [a, b], "Group", "Vec_Group")!;

        Assert.Same(group, a.Parent);
        Assert.Same(group, b.Parent);
        Assert.True(a.WorldTransform.NearlyEquals(worldA));
        Assert.True(b.WorldTransform.NearlyEquals(worldB));
        Assert.Equal(1, _document.History.UndoCount);

        SceneOperations.Ungroup(_document, [group], "Vec_Ungroup");
        Assert.Same(Layer, a.Parent);
        Assert.True(a.WorldTransform.NearlyEquals(worldA));
        Assert.DoesNotContain(group, Layer.Children);

        _document.History.Undo();
        _document.History.Undo();
        Assert.Same(inner, a.Parent);
        Assert.True(a.Transform.NearlyEquals(Matrix2D.Translation(40, 40)));
        Assert.Equal([inner, b], Layer.Children);
    }

    [Fact]
    public void Z_order_moves_within_the_parent()
    {
        var a = AddRect(0, 0);
        var b = AddRect(0, 0);
        var c = AddRect(0, 0);
        SceneOperations.ChangeZOrder(_document, [a], ZOrderMove.Forward, "z");
        Assert.Equal([b, a, c], Layer.Children);
        SceneOperations.ChangeZOrder(_document, [a], ZOrderMove.ToFront, "z");
        Assert.Equal([b, c, a], Layer.Children);
        SceneOperations.ChangeZOrder(_document, [a, c], ZOrderMove.ToBack, "z");
        Assert.Equal([c, a, b], Layer.Children);
        SceneOperations.ChangeZOrder(_document, [b], ZOrderMove.Backward, "z");
        Assert.Equal([c, b, a], Layer.Children);
        _document.History.Undo();
        Assert.Equal([c, a, b], Layer.Children);
    }

    [Fact]
    public void Moving_rewrites_the_transform_not_the_geometry()
    {
        var shape = AddRect(5, 5);
        var geometry = shape.Geometry;

        SceneOperations.Translate(_document, [shape], 10, -2, "Vec_Move");

        Assert.Same(geometry, shape.Geometry);
        Assert.Equal(Matrix2D.Translation(15, 3), shape.Transform);
        _document.History.Undo();
        Assert.Equal(Matrix2D.Translation(5, 5), shape.Transform);
    }

    [Fact]
    public void Duplicate_and_delete_are_single_steps()
    {
        var shape = AddRect(0, 0);
        var copies = SceneOperations.Duplicate(_document, [shape], 10, 10, "dup");
        var copy = Assert.IsType<VectorShape>(Assert.Single(copies));
        Assert.NotEqual(shape.Id, copy.Id);
        Assert.Equal(Matrix2D.Translation(10, 10), copy.Transform);
        Assert.Equal([shape, copy], Layer.Children);

        SceneOperations.Delete(_document, [shape, copy], "del");
        Assert.Empty(Layer.Children);
        Assert.Equal(2, _document.History.UndoCount);
        _document.History.Undo();
        Assert.Equal([shape, copy], Layer.Children);
        _document.History.Redo();
        Assert.Empty(Layer.Children);
    }

    [Fact]
    public void Scene_edit_records_nothing_when_nothing_changed_and_can_revert()
    {
        var shape = AddRect(0, 0);
        var edit = new SceneEdit(_document, [shape]);
        Assert.False(edit.Commit("noop"));

        var drag = new SceneEdit(_document, [shape]);
        shape.Transform = Matrix2D.Translation(50, 50);
        drag.Revert();
        Assert.Equal(Matrix2D.Translation(0, 0), shape.Transform);
        Assert.Equal(0, _document.History.UndoCount);
    }

    [Fact]
    public void Gradient_and_stroke_styles_compare_by_value()
    {
        Assert.Equal(LinearGradientPaint.Between(RgbaColor.Black, RgbaColor.White, 30), LinearGradientPaint.Between(RgbaColor.Black, RgbaColor.White, 30));
        Assert.NotEqual(LinearGradientPaint.Between(RgbaColor.Black, RgbaColor.White, 30), LinearGradientPaint.Between(RgbaColor.Black, RgbaColor.White, 31));
        Assert.Equal(new StrokeStyle(new SolidPaint(RgbaColor.Black), 2, [4, 2]), new StrokeStyle(new SolidPaint(RgbaColor.Black), 2, [4, 2]));
        Assert.Equal(90, LinearGradientPaint.Between(RgbaColor.Black, RgbaColor.White, 90).AngleDegrees, 6);
    }
}
