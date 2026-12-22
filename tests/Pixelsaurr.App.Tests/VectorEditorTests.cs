using Avalonia.Input;
using Colors = Avalonia.Media.Colors;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.App.Tests;

public sealed class VectorEditorTests
{
    private readonly VectorDocument _document = VectorDocument.CreateBlank("Illustration", Artboard.Presets[2], "Layer 1");
    private readonly VectorDocumentViewModel _viewModel;
    private readonly ICanvasInputHandler _input;

    public VectorEditorTests()
    {
        Localizer.Instance.SetLanguage("en");
        _viewModel = new VectorDocumentViewModel(_document, Path.GetTempPath(), new FakeDialogs());
        _input = _viewModel;
    }

    private VectorShape AddRect(double x, double y, double w = 100, double h = 50, ShapeStyle? style = null)
    {
        var shape = new VectorShape("R", new RectangleGeometry(w, h), style ?? ShapeStyle.Default) { Transform = Matrix2D.Translation(x, y) };
        _document.LayerAt(0).Children.Add(shape);
        _document.NotifySceneChanged();
        return shape;
    }

    private void Drag(double x0, double y0, double x1, double y1, KeyModifiers modifiers = KeyModifiers.None, int steps = 12)
    {
        _input.PointerPressed(new CanvasPointer(x0, y0, false, modifiers, 1));
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (double)steps;
            _input.PointerMoved(new CanvasPointer(x0 + ((x1 - x0) * t), y0 + ((y1 - y0) * t), false, modifiers, 0), true);
        }

        _input.PointerReleased(new CanvasPointer(x1, y1, false, modifiers, 0));
    }

    private void Choose(VectorToolKind kind) => _viewModel.SelectedTool = _viewModel.Tools.First(t => t.Kind == kind);

    [Fact]
    public void Dragging_an_object_is_one_undo_step_and_keeps_its_geometry()
    {
        _viewModel.SnapToObjects = false;
        var shape = AddRect(100, 100);
        var geometry = shape.Geometry;

        Drag(150, 120, 230, 170);

        Assert.Equal(1, _document.History.UndoCount);
        Assert.Same(geometry, shape.Geometry);
        Assert.True(shape.Transform.NearlyEquals(Matrix2D.Translation(180, 150)));
        Assert.Equal([shape], _viewModel.Selection);

        _document.History.Undo();
        Assert.True(shape.Transform.NearlyEquals(Matrix2D.Translation(100, 100)));
    }

    [Fact]
    public void Scaling_and_rotating_with_the_handles_change_only_the_matrix()
    {
        _viewModel.SnapToObjects = false;
        var shape = AddRect(100, 100);
        var geometry = shape.Geometry;
        _viewModel.SetSelection([shape]);

        Drag(200, 150, 300, 200);

        Assert.Equal(1, _document.History.UndoCount);
        Assert.Same(geometry, shape.Geometry);
        var bounds = Pixelsaurr.Vector.SceneQuery.WorldBounds(shape)!.Value;
        Assert.Equal(100, bounds.X, 6);
        Assert.Equal(200, bounds.Width, 6);
        Assert.Equal(100, bounds.Height, 6);

        var before = shape.Transform;
        var frame = _viewModel.Frame()!;
        var corner = frame.World(1, 0);
        Drag(corner.X + 10, corner.Y - 10, corner.X + 40, corner.Y + 60);
        Assert.Equal(2, _document.History.UndoCount);
        Assert.Same(geometry, shape.Geometry);
        Assert.NotEqual(0, shape.Transform.RotationDegrees, 1);
        _document.History.Undo();
        Assert.Equal(before, shape.Transform);
    }

    [Fact]
    public void Escape_during_a_drag_puts_the_object_back_without_an_undo_step()
    {
        _viewModel.SnapToObjects = false;
        var shape = AddRect(100, 100);
        _input.PointerPressed(new CanvasPointer(150, 120, false, KeyModifiers.None, 1));
        _input.PointerMoved(new CanvasPointer(250, 220, false, KeyModifiers.None, 0), true);
        _viewModel.Tool.Key(Key.Escape, KeyModifiers.None);
        _input.PointerReleased(new CanvasPointer(250, 220, false, KeyModifiers.None, 0));

        Assert.Equal(Matrix2D.Translation(100, 100), shape.Transform);
        Assert.Equal(0, _document.History.UndoCount);
    }

    [Fact]
    public void Click_tolerance_is_measured_in_screen_pixels_at_any_zoom()
    {
        var hairline = new ShapeStyle(null, StrokeStyle.Solid(RgbaColor.Black, 0.1));
        var line = new VectorShape("L", new LineGeometry(new Point2(0, 0), new Point2(100, 0)), hairline) { Transform = Matrix2D.Translation(0, 100) };
        _document.LayerAt(0).Children.Add(line);

        _viewModel.Display.Viewport.Set(1, 0, 0);
        Assert.Same(line, _viewModel.HitSelectable(new Point2(50, 103)));

        _viewModel.Display.Viewport.Set(4, 0, 0);
        Assert.Null(_viewModel.HitSelectable(new Point2(50, 103)));
        Assert.Same(line, _viewModel.HitSelectable(new Point2(50, 100.75)));

        _viewModel.Display.Viewport.Set(0.25, 0, 0);
        Assert.Same(line, _viewModel.HitSelectable(new Point2(50, 112)));
        Assert.Null(_viewModel.HitSelectable(new Point2(50, 120)));
    }

    [Fact]
    public void Clicking_inside_an_unfilled_shape_does_not_select_it()
    {
        var shape = AddRect(100, 100, style: new ShapeStyle(null, StrokeStyle.Solid(RgbaColor.Black, 1)));
        Drag(150, 125, 150, 125, steps: 1);
        Assert.Empty(_viewModel.Selection);
        Drag(100, 125, 100, 125, steps: 1);
        Assert.Equal([shape], _viewModel.Selection);
    }

    [Fact]
    public void Shift_click_and_marquee_build_the_selection_and_groups_select_as_a_unit()
    {
        var a = AddRect(0, 0, 20, 20);
        var b = AddRect(100, 0, 20, 20);
        var c = AddRect(200, 0, 20, 20);
        Drag(10, 10, 10, 10, steps: 1);
        Drag(110, 10, 110, 10, KeyModifiers.Shift, steps: 1);
        Assert.Equal([a, b], _viewModel.Selection);
        Drag(110, 10, 110, 10, KeyModifiers.Shift, steps: 1);
        Assert.Equal([a], _viewModel.Selection);

        Drag(90, -10, 230, 30);
        Assert.Equal([b, c], _viewModel.Selection);

        _viewModel.GroupCommand.Execute(null);
        var group = Assert.IsType<VectorGroup>(Assert.Single(_viewModel.Selection));
        _viewModel.SetSelection([]);
        Drag(205, 5, 205, 5, steps: 1);
        Assert.Equal([group], _viewModel.Selection);
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public void Shape_tool_draws_one_object_with_the_current_style_as_one_step()
    {
        _viewModel.SnapToObjects = false;
        _viewModel.StrokeWidth = 3;
        Choose(VectorToolKind.Rectangle);
        Drag(10, 20, 110, 70);
        var shape = Assert.IsType<VectorShape>(Assert.Single(_document.LayerAt(0).Children));
        Assert.Equal(new RectangleGeometry(100, 50), shape.Geometry);
        Assert.Equal(Matrix2D.Translation(10, 20), shape.Transform);
        Assert.Equal(3, shape.Style.Stroke!.Width);
        Assert.Equal(1, _document.History.UndoCount);

        Choose(VectorToolKind.Ellipse);
        Drag(200, 200, 230, 260, KeyModifiers.Shift);
        Assert.Equal(new EllipseGeometry(60, 60), ((VectorShape)_document.LayerAt(0).Children[1]).Geometry);

        Choose(VectorToolKind.Polygon);
        Drag(300, 300, 340, 300);
        var star = (VectorShape)_document.LayerAt(0).Children[2];
        Assert.Equal(new PolygonGeometry(5, 40, true, 0.5), star.Geometry);
        Assert.Equal(3, _document.History.UndoCount);
    }

    [Fact]
    public void Grid_snapping_rounds_new_shapes_to_the_grid()
    {
        _viewModel.SnapToObjects = false;
        _viewModel.SnapToGrid = true;
        _viewModel.GridSize = 10;
        Choose(VectorToolKind.Rectangle);
        Drag(12, 18, 97, 61);
        var shape = (VectorShape)_document.LayerAt(0).Children[0];
        Assert.Equal(Matrix2D.Translation(10, 20), shape.Transform);
        Assert.Equal(new RectangleGeometry(90, 40), shape.Geometry);
    }

    [Fact]
    public void Property_panel_changes_apply_to_the_selection_in_one_step()
    {
        var a = AddRect(0, 0);
        var b = AddRect(200, 0, style: new ShapeStyle(new SolidPaint(RgbaColor.White), null));
        _viewModel.SetSelection([a, b]);

        _viewModel.StrokeWidth = 7;
        Assert.Equal(7, a.Style.Stroke!.Width);
        Assert.Equal(7, b.Style.Stroke!.Width);
        Assert.Equal(new SolidPaint(RgbaColor.White), b.Style.Fill);
        Assert.Equal(1, _document.History.UndoCount);

        _viewModel.SelectedFillKind = _viewModel.FillKinds.First(k => k.Value == FillKind.Linear);
        Assert.IsType<LinearGradientPaint>(a.Style.Fill);
        _viewModel.FillColor = Colors.Red;
        Assert.Equal(new RgbaColor(255, 0, 0), ((LinearGradientPaint)b.Style.Fill!).Stops[0].Color);

        _viewModel.DashText = "4 2";
        Assert.Equal([4.0, 2.0], a.Style.Stroke!.Dash);
        _viewModel.SetSelection([a]);
        _viewModel.CornerRadius = 12;
        Assert.Equal(new RectangleGeometry(100, 50, 12), a.Geometry);
        _viewModel.PosX = 40;
        Assert.Equal(Matrix2D.Translation(40, 0), a.Transform);
    }

    [Fact]
    public void Align_and_z_order_commands_work_on_the_selection()
    {
        var a = AddRect(0, 0, 10, 10);
        var b = AddRect(50, 30, 10, 10);
        _viewModel.SetSelection([a, b]);
        _viewModel.AlignCommand.Execute(Pixelsaurr.Vector.AlignMode.Right);
        Assert.Equal(Matrix2D.Translation(50, 0), a.Transform);
        Assert.Equal(1, _document.History.UndoCount);

        _viewModel.SetSelection([a]);
        _viewModel.BringToFrontCommand.Execute(null);
        Assert.Equal([b, a], _document.LayerAt(0).Children);
    }

    [Fact]
    public void Tree_lists_layers_and_objects_top_first_and_follows_changes()
    {
        var a = AddRect(0, 0);
        var b = AddRect(10, 10);
        var layer = Assert.Single(_viewModel.Tree);
        Assert.True(layer.IsLayer);
        Assert.Equal([b, a], layer.Children.Select(i => i.Node));

        _viewModel.SetSelection([a, b]);
        _viewModel.GroupCommand.Execute(null);
        var groupRow = Assert.Single(layer.Children);
        Assert.Equal([b, a], groupRow.Children.Select(i => i.Node));

        _viewModel.AddLayerCommand.Execute(null);
        Assert.Equal(2, _viewModel.Tree.Count);
        Assert.Same(_viewModel.ActiveLayer, _viewModel.Tree[0].Node);

        Assert.Equal([_viewModel.Tree[0], layer, groupRow], _viewModel.Rows);
        Assert.Equal([0, 0, 1], _viewModel.Rows.Select(r => r.Depth));
        groupRow.IsExpanded = true;
        Assert.Equal([_viewModel.Tree[0], layer, groupRow, groupRow.Children[0], groupRow.Children[1]], _viewModel.Rows);
        Assert.Equal(2, _viewModel.Rows[3].Depth);
        layer.IsExpanded = false;
        Assert.Equal([_viewModel.Tree[0], layer], _viewModel.Rows);

        _viewModel.SelectFromTree([layer]);
        Assert.Same(_document.LayerAt(0), _viewModel.ActiveLayer);
        _viewModel.RenameText = "Background";
        Assert.Equal("Background", _document.LayerAt(0).Name);
    }

    [Fact]
    public void Arrow_keys_nudge_and_delete_removes_the_selection()
    {
        var a = AddRect(0, 0);
        _viewModel.SetSelection([a]);
        Assert.True(_viewModel.Tool.Key(Key.Right, KeyModifiers.Shift));
        Assert.Equal(Matrix2D.Translation(10, 0), a.Transform);
        _viewModel.ClearSelectionCommand.Execute(null);
        Assert.Empty(_document.LayerAt(0).Children);
        Assert.Empty(_viewModel.Selection);
    }
}
