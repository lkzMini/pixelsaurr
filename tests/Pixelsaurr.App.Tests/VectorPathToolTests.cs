using System.Text;
using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;
using SkiaSharp;
using Colors = Avalonia.Media.Colors;

namespace Pixelsaurr.App.Tests;

public sealed class VectorPathToolTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pixelsaurr-vector-tests-" + Guid.NewGuid().ToString("N"));
    private readonly VectorDocument _document = VectorDocument.CreateBlank("Illustration", Artboard.Presets[2], "Layer 1");
    private readonly FakeDialogs _dialogs = new();
    private readonly VectorDocumentViewModel _viewModel;
    private readonly ICanvasInputHandler _input;

    public VectorPathToolTests()
    {
        Localizer.Instance.SetLanguage("en");
        Directory.CreateDirectory(_root);
        _viewModel = new VectorDocumentViewModel(_document, _root, _dialogs) { SnapToObjects = false };
        _input = _viewModel;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private VectorGroup Layer => _document.LayerAt(0);

    private void Choose(VectorToolKind kind) => _viewModel.SelectedTool = _viewModel.Tools.First(t => t.Kind == kind);

    private void Click(double x, double y, KeyModifiers modifiers = KeyModifiers.None, int clicks = 1)
    {
        _input.PointerPressed(new CanvasPointer(x, y, false, modifiers, clicks));
        _input.PointerReleased(new CanvasPointer(x, y, false, modifiers, 0));
    }

    private void Drag(double x0, double y0, double x1, double y1, KeyModifiers modifiers = KeyModifiers.None, int steps = 10)
    {
        _input.PointerPressed(new CanvasPointer(x0, y0, false, modifiers, 1));
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (double)steps;
            _input.PointerMoved(new CanvasPointer(x0 + ((x1 - x0) * t), y0 + ((y1 - y0) * t), false, modifiers, 0), true);
        }

        _input.PointerReleased(new CanvasPointer(x1, y1, false, modifiers, 0));
    }

    private void Key(Key key)
    {
        var args = new KeyEventArgs { Key = key, KeyModifiers = KeyModifiers.None };
        _input.KeyDown(args);
    }

    private VectorShape AddShape(ShapeGeometry geometry, Matrix2D transform)
    {
        var shape = new VectorShape("S", geometry, ShapeStyle.Default) { Transform = transform };
        Layer.Children.Add(shape);
        _document.NotifySceneChanged();
        return shape;
    }

    [Fact]
    public void Pen_clicks_make_corners_drags_make_smooth_nodes_and_the_path_is_one_step()
    {
        Choose(VectorToolKind.Pen);
        Click(100, 100);
        Drag(200, 100, 250, 150);
        Click(300, 200);
        Assert.Empty(Layer.Children);
        Key(Avalonia.Input.Key.Enter);

        var shape = Assert.IsType<VectorShape>(Assert.Single(Layer.Children));
        var figure = Assert.Single(Assert.IsType<PathGeometry>(shape.Geometry).Figures);
        Assert.False(figure.IsClosed);
        Assert.Equal(3, figure.Nodes.Count);
        Assert.Equal(NodeKind.Corner, figure.Nodes[0].Kind);
        Assert.Equal(NodeKind.Smooth, figure.Nodes[1].Kind);
        Assert.Equal(new Point2(250, 150), figure.Nodes[1].Out);
        Assert.Equal(new Point2(150, 50), figure.Nodes[1].In);
        Assert.Null(shape.Style.Fill);
        Assert.Equal(1, _document.History.UndoCount);
        _document.History.Undo();
        Assert.Empty(Layer.Children);
    }

    [Fact]
    public void Pen_closes_on_the_first_node_and_backspace_removes_the_last_one()
    {
        Choose(VectorToolKind.Pen);
        Click(100, 100);
        Click(200, 100);
        Click(500, 500);
        Key(Avalonia.Input.Key.Back);
        Click(200, 200);
        Click(101, 101);

        var shape = Assert.IsType<VectorShape>(Assert.Single(Layer.Children));
        var figure = Assert.Single(((PathGeometry)shape.Geometry).Figures);
        Assert.True(figure.IsClosed);
        Assert.Equal([new Point2(100, 100), new Point2(200, 100), new Point2(200, 200)], figure.Nodes.Select(n => n.Anchor));
        Assert.NotNull(shape.Style.Fill);
    }

    [Fact]
    public void Pen_double_click_finishes_and_switching_tools_keeps_the_path()
    {
        Choose(VectorToolKind.Pen);
        Click(10, 10);
        Click(50, 10);
        Click(50, 10, clicks: 2);
        Assert.Equal(2, ((PathGeometry)((VectorShape)Layer.Children[0]).Geometry).Figures[0].Nodes.Count);

        Click(100, 100);
        Click(150, 100);
        Choose(VectorToolKind.Select);
        Assert.Equal(2, Layer.Children.Count);
    }

    [Fact]
    public void Dragging_a_node_of_a_rectangle_turns_it_into_a_path_in_one_step()
    {
        var shape = AddShape(new RectangleGeometry(100, 50), Matrix2D.Translation(100, 100));
        var transform = shape.Transform;
        Choose(VectorToolKind.DirectSelect);
        Click(150, 120);
        Assert.Equal([shape], _viewModel.Selection);

        Drag(100, 100, 80, 90);

        var path = Assert.IsType<PathGeometry>(shape.Geometry);
        Assert.Equal(new Point2(-20, -10), path.Figures[0].Nodes[0].Anchor);
        Assert.Equal(new Point2(100, 0), path.Figures[0].Nodes[1].Anchor);
        Assert.Equal(transform, shape.Transform);
        Assert.Equal(1, _document.History.UndoCount);
        _document.History.Undo();
        Assert.IsType<RectangleGeometry>(shape.Geometry);
    }

    [Fact]
    public void Handles_follow_the_shape_transform_and_a_drag_is_one_step()
    {
        var curve = new PathGeometry([new PathFigure([new PathNode(new Point2(0, 0), new Point2(0, 0), new Point2(50, 0)), new PathNode(new Point2(100, 0), new Point2(100, 50), new Point2(100, 0))], false)]);
        var shape = AddShape(curve, Matrix2D.Scale(2, 2) * Matrix2D.Translation(100, 100));
        _viewModel.SetSelection([shape]);
        Choose(VectorToolKind.DirectSelect);

        Drag(200, 100, 200, 140);

        var node = ((PathGeometry)shape.Geometry).Figures[0].Nodes[0];
        Assert.Equal(new Point2(50, 20), node.Out);
        Assert.Equal(new Point2(0, 0), node.Anchor);
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public void Double_click_on_a_segment_inserts_a_node_and_delete_removes_selected_nodes()
    {
        var line = new PathGeometry([new PathFigure([PathNode.Corner(0, 0), PathNode.Corner(100, 0), PathNode.Corner(100, 100)], false)]);
        var shape = AddShape(line, Matrix2D.Translation(100, 100));
        _viewModel.SetSelection([shape]);
        Choose(VectorToolKind.DirectSelect);

        Click(150, 101, clicks: 2);
        Assert.Equal(4, ((PathGeometry)shape.Geometry).Figures[0].Nodes.Count);
        Assert.Equal(new Point2(50, 0), ((PathGeometry)shape.Geometry).Figures[0].Nodes[1].Anchor);

        _viewModel.ClearSelectionCommand.Execute(null);
        Assert.Equal(3, ((PathGeometry)shape.Geometry).Figures[0].Nodes.Count);
        Assert.Contains(shape, Layer.Children);
        Assert.Equal(2, _document.History.UndoCount);
    }

    [Fact]
    public void Alt_click_on_an_anchor_toggles_corner_and_smooth()
    {
        var square = new PathGeometry([new PathFigure([PathNode.Corner(0, 0), PathNode.Corner(100, 0), PathNode.Corner(100, 100), PathNode.Corner(0, 100)], true)]);
        var shape = AddShape(square, Matrix2D.Identity);
        _viewModel.SetSelection([shape]);
        Choose(VectorToolKind.DirectSelect);

        Click(100, 0, KeyModifiers.Alt);

        Assert.Equal(NodeKind.Smooth, ((PathGeometry)shape.Geometry).Figures[0].Nodes[1].Kind);
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public void Pencil_fits_a_smooth_curve_and_closes_near_the_start()
    {
        Choose(VectorToolKind.Pencil);
        var points = Enumerable.Range(0, 120).Select(i => (X: 300 + (100 * Math.Cos(i * Math.PI / 60)), Y: 300 + (100 * Math.Sin(i * Math.PI / 60)))).ToList();
        _input.PointerPressed(new CanvasPointer(points[0].X, points[0].Y, false, KeyModifiers.None, 1));
        foreach (var (x, y) in points.Skip(1))
        {
            _input.PointerMoved(new CanvasPointer(x, y, false, KeyModifiers.None, 0), true);
        }

        _input.PointerReleased(new CanvasPointer(points[^1].X + 1, points[^1].Y, false, KeyModifiers.None, 0));

        var shape = Assert.IsType<VectorShape>(Assert.Single(Layer.Children));
        var figure = Assert.Single(((PathGeometry)shape.Geometry).Figures);
        Assert.True(figure.IsClosed);
        Assert.InRange(figure.Nodes.Count, 2, 12);
        var bounds = SceneQuery.WorldBounds(shape)!.Value;
        Assert.InRange(bounds.Width, 197, 204);
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public void Text_tool_places_new_text_and_edits_existing_text()
    {
        _dialogs.DialogAnswers[typeof(TextToolViewModel)] = vm => new TextRequest("Hello", SKTypeface.Default.FamilyName, 40, true, false, Colors.Red);
        Choose(VectorToolKind.Text);
        Click(200, 200);

        var shape = Assert.IsType<VectorShape>(Assert.Single(Layer.Children));
        var text = Assert.IsType<TextGeometry>(shape.Geometry);
        Assert.Equal(("Hello", 40.0, true), (text.Text, text.FontSize, text.Bold));
        Assert.Equal(new SolidPaint(new RgbaColor(255, 0, 0)), shape.Style.Fill);
        var bounds = SceneQuery.WorldBounds(shape)!.Value;
        Assert.InRange(bounds.Y, 195, 215);

        _dialogs.DialogAnswers[typeof(TextToolViewModel)] = vm =>
        {
            Assert.Equal("Hello", ((TextToolViewModel)vm).Text);
            return new TextRequest("Bye\nmundo", SKTypeface.Default.FamilyName, 20, false, true, Colors.Blue);
        };
        Click(bounds.X + 3, bounds.CenterY);
        Assert.Equal("Bye\nmundo", ((TextGeometry)shape.Geometry).Text);
        Assert.Single(Layer.Children);
        Assert.Equal(2, _document.History.UndoCount);

        _viewModel.SetSelection([shape]);
        _viewModel.TextFontSize = 64;
        Assert.Equal(64, ((TextGeometry)shape.Geometry).FontSize);
    }

    [Fact]
    public void Boolean_union_replaces_the_shapes_and_undo_brings_them_back()
    {
        var bottom = AddShape(new RectangleGeometry(100, 100), Matrix2D.Translation(100, 100));
        var top = AddShape(new EllipseGeometry(100, 100), Matrix2D.Translation(150, 150));
        var above = AddShape(new RectangleGeometry(10, 10), Matrix2D.Translation(500, 500));
        _viewModel.SetSelection([bottom, top]);
        Assert.True(_viewModel.CombineCommand.CanExecute(BooleanKind.Union));

        _viewModel.CombineCommand.Execute(BooleanKind.Union);

        Assert.Equal(2, Layer.Children.Count);
        var result = Assert.IsType<VectorShape>(Layer.Children[0]);
        Assert.Same(above, Layer.Children[1]);
        Assert.Equal([result], _viewModel.Selection);
        Assert.True(PathConversion.CurveSegments((PathGeometry)result.Geometry) > 0);
        Assert.Equal(new Rect2(100, 100, 150, 150), SceneQuery.WorldBounds(result)!.Value with { });
        Assert.Equal(1, _document.History.UndoCount);

        _document.History.Undo();
        Assert.Equal([bottom, top, above], Layer.Children);
    }

    [Fact]
    public void Convert_to_path_bakes_the_transform_and_keeps_the_outline()
    {
        var ellipse = AddShape(new EllipseGeometry(100, 50), Matrix2D.Rotation(30) * Matrix2D.Translation(200, 200));
        var before = SceneQuery.WorldBounds(ellipse)!.Value;
        _viewModel.SetSelection([ellipse]);

        _viewModel.ConvertToPathCommand.Execute(null);

        Assert.IsType<PathGeometry>(ellipse.Geometry);
        Assert.True(ellipse.Transform.IsIdentity);
        var after = SceneQuery.WorldBounds(ellipse)!.Value;
        Assert.InRange(after.X - before.X, -0.1, 0.1);
        Assert.InRange(after.Width - before.Width, -0.1, 0.1);
        Assert.False(_viewModel.ConvertToPathCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(VectorExportFormat.Svg, "<svg")]
    [InlineData(VectorExportFormat.Pdf, "%PDF")]
    [InlineData(VectorExportFormat.Png, "PNG")]
    public async Task Export_writes_the_chosen_format(VectorExportFormat format, string signature)
    {
        var shape = AddShape(new EllipseGeometry(100, 50), Matrix2D.Translation(10, 10));
        _viewModel.SetSelection([shape]);
        var path = Path.Combine(_root, "out." + format.ToString().ToLowerInvariant());
        _dialogs.ExportPath = path;
        _dialogs.DialogAnswers[typeof(VectorExportViewModel)] = vm =>
        {
            var dialog = (VectorExportViewModel)vm;
            dialog.Format = dialog.Formats.First(f => f.Value == format);
            dialog.Scale = dialog.Scales[1];
            dialog.SelectionOnly = true;
            Assert.Equal("204 × 104 px", dialog.PixelSizeText);
            VectorExportRequest? result = null;
            dialog.CloseRequested += (_, value) => result = value;
            dialog.AcceptCommand.Execute(null);
            return result;
        };

        await _viewModel.ExportCommand.ExecuteAsync(null);

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Contains(signature, Encoding.Latin1.GetString(bytes.AsSpan(0, Math.Min(bytes.Length, 400))), StringComparison.Ordinal);
        Assert.False(File.Exists(path + ".part"));
        if (format == VectorExportFormat.Png)
        {
            using var image = SKImage.FromEncodedData(bytes);
            Assert.Equal((204, 104), (image.Width, image.Height));
        }
    }

    [Fact]
    public async Task Placing_an_svg_adds_editable_objects_and_an_image_adds_a_picture()
    {
        var svg = Path.Combine(_root, "logo.svg");
        await File.WriteAllTextAsync(svg, """<svg xmlns="http://www.w3.org/2000/svg" width="40" height="40"><rect width="40" height="20" fill="red"/><circle cx="20" cy="30" r="10"/></svg>""");
        var png = Path.Combine(_root, "photo.png");
        using (var bitmap = new SKBitmap(300, 200))
        {
            bitmap.Erase(SKColors.Teal);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(png, data.ToArray());
        }

        await _viewModel.AddFileAsync(svg);
        await _viewModel.AddFileAsync(png);

        var group = Assert.IsType<VectorGroup>(Layer.Children[0]);
        Assert.Equal("logo", group.Name);
        Assert.Equal(2, group.Children.Count);
        var picture = Assert.IsType<VectorShape>(Layer.Children[1]);
        var image = Assert.IsType<ImageGeometry>(picture.Geometry);
        Assert.Equal((300.0, 200.0), (image.Width, image.Height));
        Assert.True(_document.Images.ContainsKey(image.ImageId));
        Assert.Equal(2, _document.History.UndoCount);
    }
}
