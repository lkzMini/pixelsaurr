using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.Tests;

/// <summary>What each action changes with a locked photo below and drawings above: only the layer, or everything.</summary>
public sealed class LayerScopeTests : IDisposable
{
    private const int Width = 200;
    private const int Height = 100;
    private static readonly PixelRect Drawn = new(100, 30, 40, 20);

    private readonly FakeDialogs _dialogs = new();
    private readonly RasterDocument _document = RasterDocument.CreateBlank("Test", Width, Height, "Photo", (200, 100, 50, 255));
    private readonly RasterDocumentViewModel _viewModel;
    private readonly ICanvasInputHandler _input;
    private readonly byte[] _photo;
    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-scope-").FullName;

    public LayerScopeTests()
    {
        Localizer.Instance.SetLanguage("en");
        _photo = [.. _document.Layers[0].Pixels.Pixels];
        _document.Layers[0].IsLocked = true;
        _document.Add(Drawing("Drawing", 1));
        _document.Add(Drawing("Other", 2));
        _viewModel = new RasterDocumentViewModel(_document, _dir, _dialogs);
        _input = _viewModel;
        _viewModel.Select(Item("Drawing"));
    }

    public void Dispose()
    {
        _viewModel.Close();
        Directory.Delete(_dir, recursive: true);
    }

    private static RasterLayer Drawing(string name, int seed)
    {
        var pixels = PixelBuffer.Empty(Width, Height);
        var data = new byte[Drawn.Area * 4];
        new Random(seed).NextBytes(data);
        for (var i = 3; i < data.Length; i += 4)
        {
            data[i] = 255;
        }

        PixelCopy.Write(pixels, Drawn, data);
        pixels.MarkPainted(Drawn);
        return new RasterLayer(name, pixels);
    }

    private RasterItem Item(string name) => _document.Tree.All().Single(n => n.Item.Name == name).Item;

    private RasterLayer Layer(string name) => (RasterLayer)Item(name);

    private Rect2? Box(string name) => _viewModel.BoxOf(Layer(name))?.Bounds;

    private void Use(RasterToolKind kind) => _viewModel.SelectedTool = _viewModel.Tools.Single(t => t.Kind == kind);

    private void Drag(double x0, double y0, double x1, double y1)
    {
        _input.PointerPressed(new CanvasPointer(x0, y0, false, KeyModifiers.None, 1));
        _input.PointerMoved(new CanvasPointer(x1, y1, false, KeyModifiers.None, 0), true);
        _input.PointerReleased(new CanvasPointer(x1, y1, false, KeyModifiers.None, 0));
    }

    /// <summary>Everything that acts on the layer or on the whole image.</summary>
    public static TheoryData<string> Actions => ["crop", "straighten", "right", "left", "half", "mirror", "flip", "resize", "adjust", "improve"];

    private async Task RunAsync(string action)
    {
        _dialogs.DialogAnswers[typeof(ResizeViewModel)] = vm => new ResizeRequest((int)((ResizeViewModel)vm).Width / 2, (int)((ResizeViewModel)vm).Height / 2, ResampleMethod.Bicubic);
        _dialogs.DialogAnswers[typeof(AdjustmentViewModel)] = vm => ((AdjustmentViewModel)vm).Values;
        switch (action)
        {
            case "crop":
                Use(RasterToolKind.Crop);
                var area = _viewModel.CropArea();
                Drag(area.X, area.Y + (area.Height / 2.0), area.X + 10, area.Y + (area.Height / 2.0));
                _viewModel.ApplyCropCommand.Execute(null);
                break;
            case "straighten":
                Use(RasterToolKind.Straighten);
                _viewModel.StraightenAngle = 5;
                await _viewModel.ApplyStraightenCommand.ExecuteAsync(null);
                break;
            case "right":
                await _viewModel.RotateClockwiseCommand.ExecuteAsync(null);
                break;
            case "left":
                await _viewModel.RotateCounterClockwiseCommand.ExecuteAsync(null);
                break;
            case "half":
                await _viewModel.Rotate180Command.ExecuteAsync(null);
                break;
            case "mirror":
                await _viewModel.FlipHorizontalCommand.ExecuteAsync(null);
                break;
            case "flip":
                await _viewModel.FlipVerticalCommand.ExecuteAsync(null);
                break;
            case "resize":
                await _viewModel.ResizeCommand.ExecuteAsync(null);
                break;
            case "improve":
                await _viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.Improve);
                break;
            default:
                await _viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.Invert);
                break;
        }

        // What a click starts and nobody waits for.
        for (var i = 0; i < 200 && _viewModel.IsBusy; i++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    private static bool IsSame(RasterLayer a, (byte[] Pixels, LayerMask? Mask) b) => a.Pixels.Pixels.AsSpan().SequenceEqual(b.Pixels) && a.Mask == b.Mask;

    private static (byte[], LayerMask?) Now(RasterLayer layer) => ([.. layer.Pixels.Pixels], layer.Mask);

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task On_a_layer_nothing_else_changes(string action)
    {
        var (before, other) = (Now(Layer("Drawing")), Now(Layer("Other")));
        Assert.False(_viewModel.EditsWholeImage);
        await RunAsync(action);

        Assert.False(IsSame(Layer("Drawing"), before));
        Assert.True(IsSame(Layer("Other"), other));
        Assert.Equal(_photo, Layer("Photo").Pixels.Pixels);
        Assert.Equal((Width, Height), (_document.Width, _document.Height));
        Assert.Empty(_dialogs.Confirmations);
        Assert.Equal("Drawing", _viewModel.SelectedItem!.Name);
        Assert.Equal(1, _document.History.UndoCount);

        _viewModel.Undo();
        Assert.True(IsSame(Layer("Drawing"), before));

        // Another step drops the one that was undone; what the history says it takes never goes below nothing.
        _viewModel.ToggleVisibleCommand.Execute(_viewModel.Rows[0]);
        Assert.InRange(_document.History.TotalBytes, 0, 1000);
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task A_locked_layer_does_not_change_and_says_why(string action)
    {
        _viewModel.Select(Item("Photo"));
        await RunAsync(action);

        Assert.Contains("locked", _viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(_photo, Layer("Photo").Pixels.Pixels);
        Assert.Null(Layer("Photo").Mask);
        Assert.Equal(0, _document.History.UndoCount);
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task On_the_whole_image_it_asks_before_changing_what_is_locked(string action)
    {
        var (before, other) = (Now(Layer("Drawing")), Now(Layer("Other")));
        _viewModel.ScopeIndex = 1;
        _dialogs.Confirms = false;
        await RunAsync(action);
        Assert.Contains("Photo", Assert.Single(_dialogs.Confirmations), StringComparison.Ordinal);
        Assert.Equal(0, _document.History.UndoCount);
        Assert.Equal(_photo, Layer("Photo").Pixels.Pixels);

        _dialogs.Confirms = true;
        await RunAsync(action);
        Assert.Equal(1, _document.History.UndoCount);
        Assert.False(IsSame(Layer("Drawing"), before));
        Assert.False(IsSame(Layer("Other"), other));

        _viewModel.Undo();
        Assert.Equal((Width, Height), (_document.Width, _document.Height));
        Assert.True(IsSame(Layer("Drawing"), before));
        Assert.Equal(_photo, Layer("Photo").Pixels.Pixels);
    }

    [Fact]
    public async Task Nothing_is_asked_when_nothing_is_locked()
    {
        Item("Photo").IsLocked = false;
        _viewModel.ScopeIndex = 1;
        await _viewModel.RotateClockwiseCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.Confirmations);
        Assert.Equal((Height, Width), (_document.Width, _document.Height));
    }

    [Fact]
    public async Task Cropping_a_layer_hides_the_rest_and_it_comes_back()
    {
        var before = _document.Layers[1].Pixels.Pixels.ToArray();
        await RunAsync("crop");
        Assert.Equal(new Rect2(110, 30, 30, 20), Box("Drawing"));
        Assert.Equal(before, Layer("Drawing").Pixels.Pixels);
        Assert.StartsWith("The rest of the layer is hidden", _viewModel.StatusMessage, StringComparison.Ordinal);

        // A second crop starts from what is left.
        await RunAsync("crop");
        Assert.Equal(new Rect2(120, 30, 20, 20), Box("Drawing"));

        _viewModel.BringBackHiddenCommand.Execute(null);
        Assert.Equal(new Rect2(100, 30, 40, 20), Box("Drawing"));
    }

    [Fact]
    public async Task What_a_crop_hides_beyond_the_canvas_stays_hidden_and_comes_back()
    {
        await _viewModel.MoveContentAsync(Item("Drawing"), 80, 0);
        await RunAsync("crop");
        await _viewModel.MoveContentAsync(Item("Drawing"), -80, 0);
        Assert.Equal(new Rect2(110, 30, 10, 20), Box("Drawing"));
        _viewModel.BringBackHiddenCommand.Execute(null);
        Assert.Equal(new Rect2(100, 30, 40, 20), Box("Drawing"));
    }

    [Fact]
    public async Task A_folder_is_cropped_turned_and_resized_as_one()
    {
        await _viewModel.MoveContentAsync(Item("Other"), 40, 0);
        _viewModel.Select(Item("Drawing"), Item("Other"));
        _viewModel.GroupCommand.Execute(null);
        var folder = _viewModel.SelectedFolder!;
        Assert.Equal(new Rect2(100, 30, 80, 20), _viewModel.BoxOf([folder])!.Value.Bounds);

        await RunAsync("crop");
        Assert.True(folder.HasMask);
        Assert.False(Layer("Drawing").HasMask);
        await RunAsync("half");
        Assert.Equal(new Rect2(140, 30, 40, 20), Box("Drawing"));
        Assert.Equal(new Rect2(100, 30, 40, 20), Box("Other"));
        var hidden = _viewModel.SelectedFolder!.Mask!;
        Assert.Equal((255, 0), (hidden.Coverage[(40 * Width) + 169], hidden.Coverage[(40 * Width) + 170]));

        await RunAsync("resize");
        Assert.Equal(new Rect2(120, 35, 20, 10), Box("Other"));
        Assert.Equal(_photo, Layer("Photo").Pixels.Pixels);
    }

    [Fact]
    public async Task Four_quarter_turns_come_back_exactly()
    {
        var before = Layer("Drawing").Pixels.Pixels.ToArray();
        for (var i = 0; i < 4; i++)
        {
            await _viewModel.RotateClockwiseCommand.ExecuteAsync(null);
        }

        Assert.Equal(before, Layer("Drawing").Pixels.Pixels);
    }

    [Fact]
    public async Task A_layer_made_small_adjusted_saved_and_made_large_again_keeps_its_quality()
    {
        var before = Layer("Drawing").Pixels.Pixels.ToArray();
        await RunAsync("resize");
        await RunAsync("adjust");
        await _viewModel.MoveContentAsync(Item("Drawing"), 7, 0);

        var path = Path.Combine(_dir, "small" + ProjectFormat.Extension);
        var serializer = new ProjectSerializer(new SkiaRasterCodec(), "test");
        await serializer.SaveAsync(ProjectSerializer.CreateSnapshot(_document), path, TestContext.Current.CancellationToken);
        var opened = (RasterDocument)serializer.Load(path, _dir);
        var viewModel = new RasterDocumentViewModel(opened, _dir, _dialogs);
        viewModel.Select(opened.Layers[1]);
        await viewModel.MoveContentAsync(opened.Layers[1], -7, 0);
        _dialogs.DialogAnswers[typeof(ResizeViewModel)] = _ => new ResizeRequest(40, 20, ResampleMethod.Bicubic);
        await viewModel.ResizeCommand.ExecuteAsync(null);

        var after = opened.Layers[1].Pixels.Pixels;
        for (var i = 0; i < before.Length; i++)
        {
            Assert.Equal(i % 4 == 3 || before[i | 3] == 0 ? before[i] : 255 - before[i], after[i]);
        }

        viewModel.Close();
    }

    [Fact]
    public async Task A_layer_that_covers_the_canvas_leaves_no_empty_corner_when_straightened()
    {
        Item("Photo").IsLocked = false;
        _viewModel.Select(Item("Photo"));
        await RunAsync("straighten");
        var pixels = Layer("Photo").Pixels;
        Assert.All(Enumerable.Range(0, Width * Height), i => Assert.Equal(255, pixels.Pixels[(i * 4) + 3]));
        Assert.Equal((Width, Height), (_document.Width, _document.Height));
    }

    [Fact]
    public async Task The_chosen_layer_stays_when_a_picture_is_added_or_the_tool_changes()
    {
        var file = Path.Combine(_dir, "new.png");
        ImageExporter.Export(Drawing("x", 3).Pixels, null, file, new ExportOptions(ExportFormat.Png), TestContext.Current.CancellationToken);
        _dialogs.Pictures = [file];
        await _viewModel.AddPictureCommand.ExecuteAsync(null);
        Assert.Equal("Drawing", _viewModel.SelectedItem!.Name);
        Assert.Equal(["Photo", "Drawing", "new", "Other"], _document.Layers.Select(l => l.Name));
        foreach (var tool in _viewModel.Tools)
        {
            _viewModel.SelectedTool = tool;
            Assert.Equal("Drawing", _viewModel.SelectedItem!.Name);
        }

        await _viewModel.StartRemoveBackgroundCommand.ExecuteAsync(BackgroundMethod.Color);
        Assert.Equal("Drawing", _viewModel.SelectedItem!.Name);
    }

    [Fact]
    public void The_card_says_what_is_being_edited()
    {
        Assert.Equal(("Drawing", "This layer", true, false), (_viewModel.SelectedRow!.Item.Name, _viewModel.ScopeLabel, _viewModel.HasScope, _viewModel.IsSelectionLocked));
        _viewModel.Select(Item("Photo"));
        Assert.True(_viewModel.IsSelectionLocked);
        _viewModel.Select(Item("Drawing"), Item("Other"));
        Assert.Equal((null, "These layers", "2 selected"), (_viewModel.SelectedRow, _viewModel.ScopeLabel, _viewModel.SelectedCount));
        _viewModel.GroupCommand.Execute(null);
        Assert.Equal(("This folder", true), (_viewModel.ScopeLabel, _viewModel.IsFolderRow));
    }

    [Fact]
    public async Task What_changes_every_layer_warns_even_when_merging_them()
    {
        _dialogs.Confirms = false;
        await _viewModel.FlattenCommand.ExecuteAsync(null);
        Assert.Equal(3, _document.Layers.Count);
        Assert.Single(_dialogs.Confirmations);
    }
}
