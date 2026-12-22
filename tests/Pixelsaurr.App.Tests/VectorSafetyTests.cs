using Avalonia.Input;
using Colors = Avalonia.Media.Colors;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.Tests;

/// <summary>The illustration editor never loses or spoils what was drawn.</summary>
public sealed class VectorSafetyTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pixelsaurr-vector-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private readonly VectorDocument _document = VectorDocument.CreateBlank("Illustration", Artboard.Presets[2], "Layer 1");
    private readonly VectorDocumentViewModel _viewModel;
    private readonly ICanvasInputHandler _input;

    public VectorSafetyTests()
    {
        Localizer.Instance.SetLanguage("en");
        _viewModel = Open(_document);
        _input = _viewModel;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private VectorGroup Layer => _document.LayerAt(0);

    private VectorDocumentViewModel Open(VectorDocument document) => new(document, _root, _dialogs) { SnapToObjects = false };

    private void Choose(VectorToolKind kind) => _viewModel.SelectedTool = _viewModel.Tools.First(t => t.Kind == kind);

    private void Press(double x, double y) => _input.PointerPressed(new CanvasPointer(x, y, false, KeyModifiers.None, 1));

    private void Move(double x, double y) => _input.PointerMoved(new CanvasPointer(x, y, false, KeyModifiers.None, 0), true);

    private void Release(double x, double y) => _input.PointerReleased(new CanvasPointer(x, y, false, KeyModifiers.None, 0));

    private void Click(double x, double y)
    {
        Press(x, y);
        Release(x, y);
    }

    private VectorShape Add(ShapeGeometry geometry, Matrix2D transform, ShapeStyle? style = null)
    {
        var shape = new VectorShape("S", geometry, style ?? ShapeStyle.Default) { Transform = transform };
        Layer.Children.Add(shape);
        _document.NotifySceneChanged();
        return shape;
    }

    private static void AssertLooksTheSame(SKImage expected, VectorDocument document, int tolerance = 90)
    {
        using var actual = VectorExport.Rasterize(document, new VectorExportOptions());
        using var before = SKBitmap.FromImage(expected);
        using var after = SKBitmap.FromImage(actual);
        var different = before.Pixels.Zip(after.Pixels).Count(p =>
            Math.Abs(p.First.Red - p.Second.Red) > tolerance || Math.Abs(p.First.Green - p.Second.Green) > tolerance || Math.Abs(p.First.Blue - p.Second.Blue) > tolerance);
        Assert.InRange(different, 0, 25);
    }

    [Fact]
    public void Saving_or_closing_keeps_the_path_that_was_being_drawn()
    {
        Choose(VectorToolKind.Pen);
        Click(10, 10);
        Click(100, 10);
        Click(100, 80);

        _viewModel.FinishPendingWork();

        Assert.True(_document.IsDirty);
        Assert.Equal(3, Assert.IsType<PathGeometry>(Assert.IsType<VectorShape>(Layer.Children[0]).Geometry).Figures[0].Nodes.Count);
    }

    [Fact]
    public void Undo_while_drawing_with_the_pen_takes_back_the_last_node()
    {
        var kept = Add(new EllipseGeometry(10, 10), Matrix2D.Identity);
        _viewModel.SetSelection([kept]);
        _viewModel.StrokeWidth = 3;
        Choose(VectorToolKind.Pen);
        Click(10, 10);
        Click(100, 10);
        Click(100, 80);

        _viewModel.Undo();
        _viewModel.Redo();
        _viewModel.FinishGesture();

        Assert.Equal(3, kept.Style.Stroke!.Width);
        Assert.Equal(2, Assert.IsType<PathGeometry>(Assert.IsType<VectorShape>(Layer.Children[1]).Geometry).Figures[0].Nodes.Count);
    }

    [Fact]
    public void Undo_during_a_drag_cancels_the_drag_and_nothing_else()
    {
        var shape = Add(new RectangleGeometry(100, 50), Matrix2D.Identity);
        _viewModel.SetSelection([shape]);
        _viewModel.PosX = 40;

        Press(90, 25);
        Move(190, 125);
        _viewModel.Undo();
        Move(250, 200);
        Release(250, 200);

        Assert.True(shape.Transform.NearlyEquals(Matrix2D.Translation(40, 0)));
        Assert.Equal(1, _document.History.UndoCount);
        _viewModel.Undo();
        Assert.True(shape.Transform.NearlyEquals(Matrix2D.Identity));
    }

    [Fact]
    public void Saving_during_a_drag_records_it_as_one_step()
    {
        var shape = Add(new RectangleGeometry(100, 50), Matrix2D.Identity);
        Press(90, 25);
        Move(100, 45);

        _viewModel.FinishGesture();
        Move(500, 500);
        Release(500, 500);

        Assert.True(shape.Transform.NearlyEquals(Matrix2D.Translation(10, 20)));
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public void Changing_a_color_keeps_the_middle_of_a_gradient_and_the_fill_of_the_other_shapes()
    {
        var (red, green, blue) = (new RgbaColor(255, 0, 0), new RgbaColor(0, 255, 0), new RgbaColor(0, 0, 255));
        var rainbow = new LinearGradientPaint(new Point2(0, 0), new Point2(1, 0), [new(0, red), new(0.4, green), new(1, blue)]);
        var a = Add(new RectangleGeometry(100, 50), Matrix2D.Identity, new ShapeStyle(rainbow, null));
        var b = Add(new RectangleGeometry(100, 50), Matrix2D.Translation(0, 100), new ShapeStyle(new SolidPaint(green), null));
        _viewModel.SetSelection([a, b]);

        _viewModel.FillColor2 = Colors.White;
        _viewModel.GradientAngle = 90;

        var changed = Assert.IsType<LinearGradientPaint>(a.Style.Fill);
        Assert.Equal([red, green, RgbaColor.White], changed.Stops.Select(s => s.Color));
        Assert.Equal(0.4, changed.Stops[1].Offset);
        Assert.Equal(90, changed.AngleDegrees, 6);
        Assert.Equal(new SolidPaint(green), b.Style.Fill);

        _viewModel.SelectedFillKind = _viewModel.FillKinds.First(k => k.Value == FillKind.Radial);
        Assert.Equal(3, Assert.IsType<RadialGradientPaint>(a.Style.Fill).Stops.Count);
        Assert.Equal(green, Assert.IsType<RadialGradientPaint>(b.Style.Fill).Stops[0].Color);
    }

    [Fact]
    public void The_opacity_shown_is_the_one_that_changes()
    {
        var inner = Add(new RectangleGeometry(100, 50), Matrix2D.Identity);
        inner.Opacity = 0.3;
        _viewModel.SetSelection([inner]);
        _viewModel.GroupCommand.Execute(null);

        Assert.Equal(100, _viewModel.ObjectOpacity);
        _viewModel.ObjectOpacity = 50;

        Assert.Equal(0.3, inner.Opacity);
        Assert.Equal(0.5, inner.Parent!.Opacity);
    }

    [Fact]
    public void Resizing_a_rotated_object_from_the_panel_does_not_slant_it()
    {
        var shape = Add(new RectangleGeometry(100, 50), Matrix2D.Rotation(30) * Matrix2D.Translation(300, 300));
        _viewModel.SetSelection([shape]);
        Assert.Equal((100.0, 50.0), (_viewModel.SizeWidth, _viewModel.SizeHeight));

        _viewModel.SizeWidth = 200;

        var m = shape.Transform;
        Assert.Equal(0, (m.A * m.C) + (m.B * m.D), 6);
        Assert.Equal(30, m.RotationDegrees, 6);
        Assert.Equal((200.0, 50.0), (_viewModel.SizeWidth, _viewModel.SizeHeight));
    }

    [Fact]
    public void A_locked_layer_or_object_is_not_deleted()
    {
        var shape = Add(new RectangleGeometry(100, 50), Matrix2D.Identity);
        _viewModel.AddLayerCommand.Execute(null);
        _viewModel.ActiveLayer = Layer;
        _viewModel.ToggleLockedCommand.Execute(_viewModel.ItemFor(Layer)!);

        _viewModel.DeleteLayerCommand.Execute(null);
        Assert.Equal(2, _document.Layers.Count);
        Assert.StartsWith("The layer is locked.", _viewModel.StatusMessage, StringComparison.Ordinal);

        _viewModel.SetSelection([shape]);
        _viewModel.ClearSelectionCommand.Execute(null);
        Assert.Contains(shape, Layer.Children);
        Assert.StartsWith("The object is locked.", _viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_an_svg_loses_is_said_after_placing_it()
    {
        var svg = Path.Combine(_root, "a.svg");
        await File.WriteAllTextAsync(svg, """<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="40" height="40"><rect width="40" height="20"/><image width="10" height="10" xlink:href="missing.png"/></svg>""", TestContext.Current.CancellationToken);

        await _viewModel.AddFileAsync(svg);

        Assert.StartsWith("Skipped what cannot be edited", _viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Joining_shapes_leaves_lines_and_open_strokes_alone()
    {
        var a = Add(new RectangleGeometry(100, 50), Matrix2D.Identity);
        var line = Add(new LineGeometry(new Point2(0, 0), new Point2(50, 50)), Matrix2D.Identity);
        var stroke = Add(new PathGeometry([new PathFigure([PathNode.Corner(0, 0), PathNode.Corner(50, 0), PathNode.Corner(50, 50)], false)]), Matrix2D.Identity,
            new ShapeStyle(null, StrokeStyle.Solid(RgbaColor.Black, 2)));
        var b = Add(new RectangleGeometry(100, 50), Matrix2D.Translation(50, 0));
        _viewModel.SetSelection([a, line, stroke, b]);

        _viewModel.CombineCommand.Execute(BooleanKind.Union);

        Assert.Equal([line, stroke], Layer.Children.Take(2));
        Assert.Equal(3, Layer.Children.Count);

        _viewModel.SetSelection([line, Layer.Children[2]]);
        Assert.False(_viewModel.CombineCommand.CanExecute(BooleanKind.Union));
    }

    public static TheoryData<double, double, double, bool> Transforms => new()
    {
        { 3, 3, 0, false },
        { 3, 1, 0, false },
        { 3, 3, 30, true },
        { 2, 4, 0, true },
    };

    [Theory]
    [MemberData(nameof(Transforms))]
    public void Convert_to_path_never_changes_the_look(double sx, double sy, double angle, bool gradient)
    {
        VectorPaint fill = gradient ? LinearGradientPaint.Between(new RgbaColor(255, 0, 0), new RgbaColor(0, 0, 255)) : new SolidPaint(new RgbaColor(0, 128, 0));
        var shape = Add(new EllipseGeometry(100, 50), Matrix2D.Scale(sx, sy) * Matrix2D.Rotation(angle) * Matrix2D.Translation(300, 300),
            new ShapeStyle(fill, StrokeStyle.Solid(RgbaColor.Black, 6)));
        using var before = VectorExport.Rasterize(_document, new VectorExportOptions());
        _viewModel.SetSelection([shape]);

        _viewModel.ConvertToPathCommand.Execute(null);

        Assert.IsType<PathGeometry>(shape.Geometry);
        AssertLooksTheSame(before, _document);
        Assert.False(_viewModel.ConvertToPathCommand.CanExecute(null));
    }

    [Fact]
    public void Joining_a_scaled_shape_keeps_the_thickness_of_its_outline()
    {
        var a = Add(new RectangleGeometry(20, 10), Matrix2D.Scale(5, 5));
        var b = Add(new RectangleGeometry(20, 10), Matrix2D.Scale(5, 5) * Matrix2D.Translation(50, 0), new ShapeStyle(null, new StrokeStyle(new SolidPaint(RgbaColor.Black), 2, [4, 1])));
        _viewModel.SetSelection([a, b]);

        _viewModel.CombineCommand.Execute(BooleanKind.Union);

        var stroke = Assert.IsType<VectorShape>(Assert.Single(Layer.Children)).Style.Stroke!;
        Assert.Equal(10, stroke.Width, 6);
        Assert.Equal([20.0, 5.0], stroke.Dash);
    }

    [Fact]
    public void Numbering_goes_on_in_a_drawing_that_already_has_objects()
    {
        Layer.Children.Add(new VectorShape("Rectangle 7", new RectangleGeometry(10, 10)));
        Layer.Children.Add(new VectorShape("IMG 20261222", new RectangleGeometry(10, 10)));

        Assert.Equal("Ellipse 8", Open(_document).NewName(VectorToolKind.Ellipse));
    }

    [Theory]
    [InlineData(VectorToolKind.Rectangle)]
    [InlineData(VectorToolKind.Pencil)]
    public void A_click_without_dragging_says_what_to_do(VectorToolKind kind)
    {
        Choose(kind);
        Click(100, 100);

        Assert.Empty(Layer.Children);
        Assert.Equal("Hold the button and drag to draw the shape.", _viewModel.StatusMessage);
    }

    [Fact]
    public async Task Copied_objects_stay_editable_in_another_drawing()
    {
        var picture = Path.Combine(_root, "p.png");
        using (var bitmap = new SKBitmap(30, 20))
        {
            bitmap.Erase(SKColors.Teal);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(picture, data.ToArray(), TestContext.Current.CancellationToken);
        }

        await _viewModel.AddFileAsync(picture);
        Add(new RectangleGeometry(100, 50), Matrix2D.Translation(5, 5));
        _viewModel.SelectAllCommand.Execute(null);
        await _viewModel.CopyCommand.ExecuteAsync(null);

        var other = VectorDocument.CreateBlank("Other", Artboard.Presets[2], "Layer 1");
        var pasted = Open(other);
        await pasted.PasteCommand.ExecuteAsync(null);
        await pasted.PasteCommand.ExecuteAsync(null);

        Assert.Equal(4, other.LayerAt(0).Children.Count);
        Assert.Equal(2, other.History.UndoCount);
        var image = Assert.IsType<ImageGeometry>(Assert.IsType<VectorShape>(other.LayerAt(0).Children[0]).Geometry);
        Assert.True(other.Images.ContainsKey(image.ImageId));
        Assert.True(other.LayerAt(0).Children[1].Transform.NearlyEquals(Matrix2D.Translation(15, 15)));
        Assert.True(other.LayerAt(0).Children[3].Transform.NearlyEquals(Matrix2D.Translation(25, 25)));
        Assert.NotNull(_dialogs.Clipboard!.Picture);
    }

    [Fact]
    public async Task Cut_removes_the_objects_and_undo_brings_them_back()
    {
        var shape = Add(new RectangleGeometry(100, 50), Matrix2D.Identity);
        _viewModel.SetSelection([shape]);

        await _viewModel.CutCommand.ExecuteAsync(null);
        Assert.Empty(Layer.Children);
        await _viewModel.PasteCommand.ExecuteAsync(null);
        Assert.Single(Layer.Children);

        _viewModel.Undo();
        _viewModel.Undo();
        Assert.Equal([shape], Layer.Children);
    }

    [Fact]
    public async Task A_photo_taken_sideways_is_placed_upright()
    {
        var path = Path.Combine(_root, "sideways.jpg");
        using (var photo = new ImageMagick.MagickImage(ImageMagick.MagickColors.Red, 60, 20))
        {
            photo.Composite(new ImageMagick.MagickImage(ImageMagick.MagickColors.Blue, 30, 20), 30, 0);
            photo.Orientation = ImageMagick.Orientation.RightTop;
            var exif = new ImageMagick.ExifProfile();
            exif.SetValue(ImageMagick.ExifTag.Orientation, (ushort)6);
            photo.SetProfile(exif);
            await photo.WriteAsync(path, TestContext.Current.CancellationToken);
        }

        await _viewModel.AddFileAsync(path);

        var shape = Assert.IsType<VectorShape>(Assert.Single(Layer.Children));
        Assert.Equal(new ImageGeometry(((ImageGeometry)shape.Geometry).ImageId, 20, 60), shape.Geometry);
        using var image = VectorExport.Rasterize(_document, new VectorExportOptions());
        using var bitmap = SKBitmap.FromImage(image);
        Assert.InRange(bitmap.GetPixel(540, 520).Red, 200, 255);
        Assert.InRange(bitmap.GetPixel(540, 560).Blue, 200, 255);
    }

    [Fact]
    public async Task A_failed_export_leaves_the_previous_file_and_no_leftovers()
    {
        Add(new RectangleGeometry(100, 50), Matrix2D.Identity);
        var path = Path.Combine(_root, "out.png");
        await File.WriteAllTextAsync(path, "previous", TestContext.Current.CancellationToken);

        Assert.False(await _viewModel.ExportToAsync(path, VectorExportFormat.Png, new VectorExportOptions(Scale: 1000)));

        Assert.Single(_dialogs.Messages);
        Assert.Equal("previous", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal([path], Directory.GetFiles(_root));
    }
}
