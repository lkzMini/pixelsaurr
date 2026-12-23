using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.Tests;

/// <summary>Layers chosen, moved, scaled and turned on the canvas, over a locked photo.</summary>
public sealed class MoveToolTests : IDisposable
{
    private const int Width = 400;
    private const int Height = 300;
    private static readonly PixelRect Drawn = new(100, 60, 80, 40);
    private static readonly PixelRect OtherDrawn = new(250, 210, 60, 50);

    private readonly FakeDialogs _dialogs = new();
    private readonly RasterDocument _document = RasterDocument.CreateBlank("Test", Width, Height, "Photo", (200, 100, 50, 255));
    private readonly RasterDocumentViewModel _viewModel;
    private readonly ICanvasInputHandler _input;
    private readonly byte[] _photo;
    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-move-").FullName;

    public MoveToolTests()
    {
        Localizer.Instance.SetLanguage("en");
        _photo = [.. _document.Layers[0].Pixels.Pixels];
        _document.Layers[0].IsLocked = true;
        _document.Add(Drawing("Drawing", 1, Drawn));
        _document.Add(Drawing("Other", 2, OtherDrawn));
        _viewModel = new RasterDocumentViewModel(_document, _dir, _dialogs);
        _input = _viewModel;
        _viewModel.Select(Item("Drawing"));
        _viewModel.SelectedTool = _viewModel.Tools.Single(t => t.Kind == RasterToolKind.Move);
    }

    public void Dispose()
    {
        Assert.Equal(_photo, Layer("Photo").Pixels.Pixels);
        _viewModel.Close();
        Directory.Delete(_dir, recursive: true);
    }

    private static RasterLayer Drawing(string name, int seed, PixelRect area)
    {
        var pixels = PixelBuffer.Empty(Width, Height);
        var data = new byte[area.Area * 4];
        new Random(seed).NextBytes(data);
        for (var i = 3; i < data.Length; i += 4)
        {
            data[i] = 255;
        }

        PixelCopy.Write(pixels, area, data);
        pixels.MarkPainted(area);
        return new RasterLayer(name, pixels);
    }

    private RasterItem Item(string name) => _document.Tree.All().Single(n => n.Item.Name == name).Item;

    private RasterLayer Layer(string name) => (RasterLayer)Item(name);

    private Rect2 Box(string name) => _viewModel.BoxOf(Layer(name))!.Value.Bounds;

    private string[] Selected => [.. _viewModel.SelectedItems.Select(i => i.Name).Order()];

    private async Task DragAsync(double x0, double y0, double x1, double y1, KeyModifiers modifiers = KeyModifiers.Control)
    {
        var steps = _document.History.UndoCount;
        _input.PointerPressed(new CanvasPointer(x0, y0, false, modifiers, 1));
        _input.PointerMoved(new CanvasPointer((x0 + x1) / 2, (y0 + y1) / 2, false, modifiers, 0), true);
        _input.PointerMoved(new CanvasPointer(x1, y1, false, modifiers, 0), true);
        _input.PointerReleased(new CanvasPointer(x1, y1, false, modifiers, 0));
        for (var i = 0; i < 100 && _document.History.UndoCount == steps; i++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        await Task.Delay(20, TestContext.Current.CancellationToken);
    }

    private void Click(double x, double y, KeyModifiers modifiers = KeyModifiers.None)
    {
        _input.PointerPressed(new CanvasPointer(x, y, false, modifiers, 1));
        _input.PointerReleased(new CanvasPointer(x + 1, y, false, modifiers, 0));
    }

    private static void Near(Rect2 expected, Rect2 actual, double tolerance = 0.01)
    {
        Assert.Equal(expected.X, actual.X, tolerance);
        Assert.Equal(expected.Y, actual.Y, tolerance);
        Assert.Equal(expected.Width, actual.Width, tolerance);
        Assert.Equal(expected.Height, actual.Height, tolerance);
    }

    [Fact]
    public void A_click_chooses_the_layer_that_is_there()
    {
        Click(270, 230);
        Assert.Equal(["Other"], Selected);
        Click(120, 80);
        Assert.Equal(["Drawing"], Selected);
        Click(20, 250);
        Assert.Equal(["Photo"], Selected);
        Assert.Equal(0, _document.History.UndoCount);
    }

    [Fact]
    public void A_click_with_control_or_shift_adds_and_takes_away()
    {
        Click(270, 230, KeyModifiers.Control);
        Assert.Equal(["Drawing", "Other"], Selected);
        Click(120, 80, KeyModifiers.Shift);
        Assert.Equal(["Other"], Selected);
    }

    [Fact]
    public void A_click_does_not_choose_what_is_hidden()
    {
        Item("Other").IsVisible = false;
        Click(270, 230);
        Assert.Equal(["Photo"], Selected);
    }

    [Fact]
    public async Task Dragging_moves_the_layer_in_one_step()
    {
        await DragAsync(120, 80, 143, 91);
        Near(new Rect2(123, 71, 80, 40), Box("Drawing"));
        Near(new Rect2(250, 210, 60, 50), Box("Other"));
        Assert.Equal(1, _document.History.UndoCount);
        _viewModel.Undo();
        Near(new Rect2(100, 60, 80, 40), Box("Drawing"));
    }

    [Fact]
    public async Task Dragging_another_layer_chooses_it_and_never_takes_the_locked_photo()
    {
        await DragAsync(270, 230, 260, 220);
        Assert.Equal(["Other"], Selected);
        Near(new Rect2(240, 200, 60, 50), Box("Other"));

        _viewModel.Select(Item("Photo"));
        await DragAsync(20, 250, 60, 280);
        Assert.Contains("locked", _viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Theory]
    [InlineData(180, 100, 260, 140, 100, 60, 160, 80)]
    [InlineData(100, 60, 140, 80, 140, 80, 40, 20)]
    [InlineData(180, 60, 220, 40, 100, 40, 120, 60)]
    [InlineData(100, 100, 60, 120, 60, 60, 120, 60)]
    public async Task A_corner_scales_keeping_the_proportions(double x0, double y0, double x1, double y1, double x, double y, double w, double h)
    {
        await DragAsync(x0, y0, x1, y1);
        Near(new Rect2(x, y, w, h), Box("Drawing"));
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public async Task Shift_frees_the_proportions_and_alt_scales_from_the_center()
    {
        await DragAsync(180, 100, 220, 110, KeyModifiers.Control | KeyModifiers.Shift);
        Near(new Rect2(100, 60, 120, 50), Box("Drawing"));
        _viewModel.Undo();
        await DragAsync(180, 100, 200, 110, KeyModifiers.Control | KeyModifiers.Alt);
        Near(new Rect2(80, 50, 120, 60), Box("Drawing"));
    }

    [Fact]
    public async Task Made_small_and_large_again_it_is_exactly_as_before()
    {
        var before = Layer("Drawing").Pixels.Pixels.ToArray();
        await DragAsync(180, 100, 110, 65);
        Near(new Rect2(100, 60, 10, 5), Box("Drawing"));
        await DragAsync(110, 65, 180, 100);
        Near(new Rect2(100, 60, 80, 40), Box("Drawing"));
        Assert.Equal(before, Layer("Drawing").Pixels.Pixels);
    }

    [Fact]
    public async Task The_round_handle_turns_and_shift_goes_in_steps()
    {
        // Its center is (140, 80); the handle is 28 px above the top side.
        await DragAsync(140, 32, 188, 80);
        Near(new Rect2(120, 40, 40, 80), Box("Drawing"));
        _viewModel.Undo();
        await DragAsync(140, 32, 165, 40, KeyModifiers.Shift);
        Assert.Equal(30, _viewModel.BoxOf(Layer("Drawing"))!.Value.Place.RotationDegrees, 1e-6);
    }

    [Fact]
    public async Task Turned_and_back_it_is_exactly_as_before()
    {
        var before = Layer("Drawing").Pixels.Pixels.ToArray();
        await DragAsync(140, 32, 174, 46, KeyModifiers.Shift);
        var box = _viewModel.BoxOf(Layer("Drawing"))!.Value;
        Assert.Equal(45, box.Place.RotationDegrees, 1e-6);
        var corners = box.Corners;
        var up = (Point2.Lerp(corners[0], corners[1], 0.5) - box.Center) * (48 / 20.0);
        await DragAsync(140 + up.X, 80 + up.Y, 140, 32, KeyModifiers.Shift);
        Near(new Rect2(100, 60, 80, 40), Box("Drawing"));
        Assert.Equal(before, Layer("Drawing").Pixels.Pixels);
    }

    [Fact]
    public async Task It_lines_up_with_the_middle_the_edges_and_other_layers()
    {
        // 60 to the right centers it (200); 3 px short is near enough.
        await DragAsync(120, 80, 177, 80, KeyModifiers.None);
        Near(new Rect2(160, 60, 80, 40), Box("Drawing"));
        // Its left side with the edge of the image.
        await DragAsync(180, 80, 24, 80, KeyModifiers.None);
        Near(new Rect2(0, 60, 80, 40), Box("Drawing"));
        // Its top with the top of the other layer.
        await DragAsync(20, 80, 60, 226, KeyModifiers.None);
        Assert.Equal(210, Box("Drawing").Y, 0.01);
    }

    [Fact]
    public async Task A_folder_and_several_layers_change_as_one()
    {
        _viewModel.Select(Item("Drawing"), Item("Other"));
        _viewModel.GroupCommand.Execute(null);
        var folder = _viewModel.SelectedFolder!;
        Near(new Rect2(100, 60, 210, 200), _viewModel.BoxOf([folder])!.Value.Bounds);
        await DragAsync(310, 260, 205, 160);
        Near(new Rect2(100, 60, 105, 100), _viewModel.BoxOf([_viewModel.SelectedFolder!])!.Value.Bounds, 1);
        Near(new Rect2(100, 60, 40, 20), Box("Drawing"), 1);
        _viewModel.Undo();
        Near(new Rect2(100, 60, 80, 40), Box("Drawing"));
        Near(new Rect2(250, 210, 60, 50), Box("Other"));
    }

    [Fact]
    public async Task A_locked_layer_has_no_handles()
    {
        Item("Drawing").IsLocked = true;
        await DragAsync(180, 100, 260, 140);
        Near(new Rect2(100, 60, 80, 40), Box("Drawing"));
        Assert.Equal(0, _document.History.UndoCount);
    }

    [Fact]
    public void Escape_leaves_it_where_it_was()
    {
        _input.PointerPressed(new CanvasPointer(120, 80, false, KeyModifiers.None, 1));
        _input.PointerMoved(new CanvasPointer(220, 180, false, KeyModifiers.None, 0), true);
        var escape = new KeyEventArgs { Key = Key.Escape };
        _input.KeyDown(escape);
        Assert.True(escape.Handled);
        _input.PointerReleased(new CanvasPointer(220, 180, false, KeyModifiers.None, 0));
        Near(new Rect2(100, 60, 80, 40), Box("Drawing"));
        Assert.Equal(0, _document.History.UndoCount);
    }
}
