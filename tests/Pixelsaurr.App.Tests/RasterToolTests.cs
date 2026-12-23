using Avalonia.Input;
using Avalonia.Media;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.Tests;

public sealed class RasterToolTests : IDisposable
{
    private readonly FakeDialogs _dialogs = new();
    private readonly RasterDocument _document = RasterDocument.CreateBlank("Test", 200, 100, "Background", (255, 255, 255, 255));
    private readonly RasterDocumentViewModel _viewModel;
    private readonly ICanvasInputHandler _input;
    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-tools-").FullName;

    public RasterToolTests()
    {
        Localizer.Instance.SetLanguage("en");
        _viewModel = new RasterDocumentViewModel(_document, _dir, _dialogs);
        _input = _viewModel;
    }

    public void Dispose()
    {
        _viewModel.Close();
        Directory.Delete(_dir, recursive: true);
    }

    private PixelBuffer Pixels => _document.Layers[0].Pixels;

    private (int R, int G, int B, int A) At(int x, int y)
    {
        var i = (y * Pixels.Stride) + (x * 4);
        return (Pixels.Pixels[i + 2], Pixels.Pixels[i + 1], Pixels.Pixels[i], Pixels.Pixels[i + 3]);
    }

    /// <summary>How much of that point is seen, from 0 to 255, with what the layers hide.</summary>
    private int Seen(int x, int y)
    {
        var flat = Compositor.Flatten([.. _document.Layers.Select(LayerState.Of)], _document.Width, _document.Height);
        return flat.Pixels[(y * flat.Stride) + (x * 4) + 3];
    }

    private void Use(RasterToolKind kind) => _viewModel.SelectedTool = _viewModel.Tools.Single(t => t.Kind == kind);

    private void Drag(double x0, double y0, double x1, double y1, KeyModifiers modifiers = KeyModifiers.None)
    {
        _input.PointerPressed(new CanvasPointer(x0, y0, false, modifiers, 1));
        _input.PointerMoved(new CanvasPointer((x0 + x1) / 2, (y0 + y1) / 2, false, modifiers, 0), true);
        _input.PointerMoved(new CanvasPointer(x1, y1, false, modifiers, 0), true);
        _input.PointerReleased(new CanvasPointer(x1, y1, false, modifiers, 0));
    }

    [Fact]
    public void Brush_stroke_is_one_undo_step()
    {
        Use(RasterToolKind.Brush);
        _viewModel.Foreground = Colors.Red;
        _viewModel.BrushSize = 10;
        _viewModel.BrushHardness = 100;

        Drag(20, 50, 120, 50);

        Assert.Equal((255, 0, 0, 255), At(70, 50));
        Assert.Equal((255, 255, 255, 255), At(70, 70));
        Assert.Equal(1, _document.History.UndoCount);
        _document.History.Undo();
        Assert.Equal((255, 255, 255, 255), At(70, 50));
    }

    [Fact]
    public void Tools_refuse_locked_layers_with_a_message()
    {
        _document.Layers[0].IsLocked = true;
        Use(RasterToolKind.Brush);

        Drag(20, 50, 120, 50);

        Assert.Equal((255, 255, 255, 255), At(70, 50));
        Assert.Equal(0, _document.History.UndoCount);
        Assert.StartsWith("The layer is locked.", _viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Eraser_inside_selection_only()
    {
        Use(RasterToolKind.RectangleSelect);
        Drag(0, 0, 100, 100);
        Assert.NotNull(_document.Selection);

        Use(RasterToolKind.Eraser);
        _viewModel.BrushSize = 20;
        Drag(50, 50, 150, 50);

        Assert.Equal(0, At(80, 50).A);
        Assert.Equal(255, At(130, 50).A);
    }

    [Fact]
    public async Task Wand_adds_and_takes_away_as_the_options_bar_says()
    {
        Use(RasterToolKind.Shape);
        _viewModel.Foreground = Colors.Red;
        Drag(20, 20, 60, 60);
        Drag(120, 20, 160, 60);

        await _viewModel.SelectColorAsync(30, 30, _viewModel.SelectionModeFor(KeyModifiers.None));
        Assert.Equal((255, 0), (_document.Selection!.At(30, 30), _document.Selection.At(130, 30)));

        _viewModel.SelectedSelectionMode = _viewModel.SelectionModes.Single(m => m.Mode == SelectionMode.Add);
        await _viewModel.SelectColorAsync(130, 30, _viewModel.SelectionModeFor(KeyModifiers.None));
        Assert.Equal((255, 255), (_document.Selection!.At(30, 30), _document.Selection.At(130, 30)));

        await _viewModel.SelectColorAsync(30, 30, _viewModel.SelectionModeFor(KeyModifiers.Alt));
        Assert.Equal((0, 255), (_document.Selection!.At(30, 30), _document.Selection.At(130, 30)));
        _document.History.Undo();
        Assert.Equal(255, _document.Selection!.At(30, 30));
    }

    [Fact]
    public async Task Painting_over_a_spot_removes_it_when_the_button_is_released()
    {
        Use(RasterToolKind.Brush);
        _viewModel.BrushSize = 8;
        Drag(100, 50, 101, 50);
        Assert.Equal(0, At(100, 50).R);

        Use(RasterToolKind.Spot);
        _viewModel.BrushSize = 20;
        Drag(98, 50, 103, 50);
        for (var i = 0; i < 500 && _document.History.UndoCount < 2; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.InRange(At(100, 50).R, 250, 255);
        _document.History.Undo();
        Assert.Equal(0, At(100, 50).R);
    }

    [Fact]
    public void Clone_asks_first_where_to_copy_from()
    {
        Use(RasterToolKind.Shape);
        _viewModel.Foreground = Colors.Red;
        Drag(0, 0, 40, 100);
        Use(RasterToolKind.Clone);
        _viewModel.BrushSize = 20;
        Assert.StartsWith("Click on what you want to copy from.", _viewModel.NextStep, StringComparison.Ordinal);
        Drag(20, 50, 20, 50);
        Assert.StartsWith("Now paint", _viewModel.NextStep, StringComparison.Ordinal);
        Assert.Equal(1, _document.History.UndoCount);

        Drag(150, 50, 150, 50);
        Assert.Equal((255, 0, 0, 255), At(150, 50));
        Assert.Equal((255, 255, 255, 255), At(120, 50));
        Assert.Equal(2, _document.History.UndoCount);
    }

    [Fact]
    public async Task Removing_the_background_marks_it_and_leaves_the_rest()
    {
        Use(RasterToolKind.Shape);
        _viewModel.Foreground = Colors.Red;
        Drag(60, 30, 140, 100);

        await _viewModel.StartRemoveBackgroundCommand.ExecuteAsync(BackgroundMethod.Color);
        Assert.True(_viewModel.IsRemovingBackground);
        Assert.StartsWith("What is tinted red will be removed", _viewModel.NextStep, StringComparison.Ordinal);
        Assert.Equal((255, 0), (_document.Selection!.At(5, 5), _document.Selection.At(100, 60)));

        await _viewModel.RemoveSelectedCommand.ExecuteAsync(null);
        Assert.Equal((0, 255), (Seen(5, 5), Seen(100, 60)));
        Assert.Equal(255, At(5, 5).A);
        Assert.Null(_document.Selection);
        Assert.False(_viewModel.IsRemovingBackground);
        Assert.StartsWith("Done", _viewModel.StatusMessage, StringComparison.Ordinal);

        _document.History.Undo();
        Assert.Equal(255, Seen(5, 5));
        Assert.False(_viewModel.HasHidden);
        Assert.NotNull(_document.Selection);
    }

    /// <summary>A white wall, a strip a bit darker at the bottom, and a red box in the middle.</summary>
    private async Task MarkBackground()
    {
        Use(RasterToolKind.Shape);
        _viewModel.Foreground = Color.FromRgb(225, 225, 225);
        Drag(0, 80, 200, 100);
        _viewModel.Foreground = Colors.Red;
        Drag(60, 30, 140, 60);
        await _viewModel.StartRemoveBackgroundCommand.ExecuteAsync(BackgroundMethod.Color);
        _viewModel.BackgroundTolerance = 10;
        await Settled();
    }

    private async Task Settled()
    {
        for (var i = 0; i < 500 && _viewModel.IsMarkingBackground; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.False(_viewModel.IsMarkingBackground);
    }

    private (byte Wall, byte Strip, byte Box) Marked() => (_document.Selection!.At(5, 5), _document.Selection.At(100, 90), _document.Selection.At(100, 45));

    [Fact]
    public async Task The_mark_of_the_background_follows_the_tolerance_and_keeps_the_clicks()
    {
        await MarkBackground();
        Assert.Equal((255, 0, 0), Marked());
        _viewModel.BackgroundTolerance = 40;
        await Settled();
        Assert.Equal((255, 255, 0), Marked());

        // Added and taken away by hand, whatever the tolerance says afterwards.
        await _viewModel.SelectColorAsync(100, 45, _viewModel.SelectionModeFor(KeyModifiers.None));
        await _viewModel.SelectColorAsync(5, 5, _viewModel.SelectionModeFor(KeyModifiers.Alt));
        Assert.Equal((0, 0, 255), Marked());
        _viewModel.BackgroundTolerance = 60;
        await Settled();
        Assert.Equal((0, 0, 255), Marked());
        Assert.True(_viewModel.IsRemovingBackground);
    }

    [Fact]
    public async Task The_other_settings_of_the_mark_are_followed_too()
    {
        await MarkBackground();
        Assert.Equal(0, _document.Selection!.At(63, 45));
        _viewModel.BackgroundTrim = 6;
        await Settled();
        Assert.Equal((255, 0), (_document.Selection!.At(63, 45), _document.Selection.At(70, 45)));

        _viewModel.SelectionSoftness = 20;
        await Settled();
        Assert.InRange(_document.Selection!.At(65, 45), (byte)60, (byte)200);
        Assert.Equal(20, _viewModel.SelectionSoftness);

        // A hole of the colour of the wall inside the box.
        _viewModel.SelectionSoftness = 0;
        await Settled();
        _viewModel.DeselectCommand.Execute(null);
        Use(RasterToolKind.Shape);
        _viewModel.Foreground = Colors.White;
        Drag(90, 38, 110, 52);
        await _viewModel.StartRemoveBackgroundCommand.ExecuteAsync(BackgroundMethod.Color);
        Assert.Equal(0, _document.Selection!.At(100, 45));
        _viewModel.BackgroundConnected = false;
        await Settled();
        Assert.Equal(255, _document.Selection!.At(100, 45));
    }

    [Fact]
    public async Task Adjusting_the_mark_is_one_undo_step_and_can_go_on_after_undoing_the_removal()
    {
        await MarkBackground();
        var steps = _document.History.UndoCount;
        foreach (var tolerance in new[] { 20, 40, 50 })
        {
            _document.History.EndMerge();
            _viewModel.BackgroundTolerance = tolerance;
            await Settled();
        }

        await _viewModel.SelectColorAsync(100, 45, SelectionMode.Add);
        _viewModel.BackgroundTrim = 2;
        await _viewModel.RemoveSelectedCommand.ExecuteAsync(null);
        Assert.Equal(steps + 1, _document.History.UndoCount);
        Assert.False(_viewModel.IsRemovingBackground);
        Assert.Equal((0, 0), (Seen(5, 5), Seen(100, 45)));

        _viewModel.BackgroundTolerance = 3;
        _document.History.Undo();
        Assert.True(_viewModel.IsRemovingBackground);
        Assert.Equal((50, 2), (_viewModel.BackgroundTolerance, _viewModel.BackgroundTrim));
        Assert.Equal((255, 255, 255), Marked());
        _viewModel.BackgroundTolerance = 10;
        await Settled();
        Assert.Equal((255, 0, 255), Marked());
        Assert.Equal(steps, _document.History.UndoCount);

        _document.History.Undo();
        Assert.Null(_document.Selection);
        Assert.False(_viewModel.IsRemovingBackground);
        _document.History.Redo();
        Assert.True(_viewModel.IsRemovingBackground);
        Assert.Equal((255, 0, 255), Marked());
    }

    [Fact]
    public async Task A_mark_with_nothing_in_it_can_still_be_adjusted()
    {
        await _viewModel.StartRemoveBackgroundCommand.ExecuteAsync(BackgroundMethod.Color);
        await _viewModel.SelectColorAsync(5, 5, SelectionMode.Subtract);
        Assert.Null(_document.Selection);
        Assert.True(_viewModel.IsRemovingBackground);
        await _viewModel.SelectColorAsync(5, 5, SelectionMode.Add);
        Assert.Equal(255, _document.Selection!.At(5, 5));
        await _viewModel.SelectColorAsync(5, 5, SelectionMode.Replace);
        Assert.False(_viewModel.IsRemovingBackground);
    }

    [Fact]
    public async Task What_changes_a_photo_says_that_the_layer_is_empty_instead_of_choosing_another()
    {
        _viewModel.AddLayerCommand.Execute(null);
        var steps = _document.History.UndoCount;
        foreach (var start in (Func<Task>[])[
            () => _viewModel.StartRemoveBackgroundCommand.ExecuteAsync(BackgroundMethod.Color), () => _viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.Invert),
            () => _viewModel.ApplyToSubjectCommand.ExecuteAsync(SubjectEffect.GrayBackground), () => StartAsync(RasterToolKind.Spot)])
        {
            _viewModel.StatusMessage = string.Empty;
            await start();
            Assert.StartsWith("There is nothing to change on this layer", _viewModel.StatusMessage, StringComparison.Ordinal);
            Assert.Same(_document.Layers[1], _viewModel.SelectedLayer);
        }

        Assert.Equal(steps, _document.History.UndoCount);

        Task StartAsync(RasterToolKind kind)
        {
            _viewModel.StartToolCommand.Execute(kind);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Keeping_only_the_selection_takes_out_everything_else()
    {
        Use(RasterToolKind.EllipseSelect);
        Drag(50, 0, 150, 100);
        await _viewModel.KeepSelectedCommand.ExecuteAsync(null);
        Assert.Equal((0, 255), (Seen(20, 50), Seen(100, 50)));
    }

    [Fact]
    public void Hiding_erases_nothing_and_comes_back_with_the_same_brush()
    {
        Use(RasterToolKind.Hide);
        _viewModel.BrushSize = 20;
        _viewModel.SelectedHideMode = _viewModel.HideModes[1];
        Drag(20, 50, 120, 50);
        Assert.StartsWith("Nothing is hidden", _viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, _document.History.UndoCount);

        _viewModel.SelectedHideMode = _viewModel.HideModes[0];
        Drag(20, 50, 120, 50);
        Assert.Equal((0, 255, 255), (Seen(70, 50), At(70, 50).A, Seen(70, 80)));
        Assert.Equal(1, _document.History.UndoCount);

        Drag(60, 50, 80, 50, KeyModifiers.Alt);
        Assert.Equal((255, 0), (Seen(70, 50), Seen(30, 50)));

        _viewModel.SeesHidden = true;
        Assert.Equal(255, Seen(30, 50));
        _viewModel.SeesHidden = false;
        Assert.Equal(0, Seen(30, 50));

        while (_document.History.CanUndo)
        {
            _document.History.Undo();
        }

        Assert.False(_viewModel.HasHidden);
        Assert.Equal(255, Seen(30, 50));
        _document.History.Redo();
        Assert.Equal(0, Seen(70, 50));
    }

    [Fact]
    public async Task What_is_hidden_can_all_come_back_or_be_erased_for_good()
    {
        Assert.False(_viewModel.BringBackHiddenCommand.CanExecute(null));
        Use(RasterToolKind.Hide);
        _viewModel.BrushSize = 20;
        Drag(20, 50, 120, 50);
        _viewModel.BringBackHiddenCommand.Execute(null);
        Assert.False(_viewModel.HasHidden);
        Assert.Equal(255, Seen(70, 50));
        _document.History.Undo();

        await _viewModel.EraseHiddenCommand.ExecuteAsync(null);
        Assert.False(_viewModel.HasHidden);
        Assert.Equal((0, 255), (At(70, 50).A, At(70, 80).A));
        _document.History.Undo();
        Assert.Equal((0, 255), (Seen(70, 50), At(70, 50).A));
    }

    [Fact]
    public void Painting_on_what_is_hidden_says_why_nothing_shows()
    {
        Use(RasterToolKind.Hide);
        Drag(20, 50, 120, 50);
        Use(RasterToolKind.Brush);
        _input.PointerPressed(new CanvasPointer(70, 50, false, KeyModifiers.None, 1));
        Assert.StartsWith("This part of the layer is hidden", _viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Drawing_along_the_horizon_turns_the_image_and_applying_leaves_no_empty_corners()
    {
        var (width, height) = (_document.Width, _document.Height);
        Use(RasterToolKind.Straighten);
        Assert.False(_viewModel.ApplyStraightenCommand.CanExecute(null));
        Drag(20, 20, 120, 30);
        Assert.Equal(-5.7, _viewModel.StraightenAngle, 1);
        Assert.Equal(-5.7, _viewModel.Display.PreviewAngle, 1);
        Assert.Equal(0, _document.History.UndoCount);

        await _viewModel.ApplyStraightenCommand.ExecuteAsync(null);
        Assert.True(_document.Width < width && _document.Height < height);
        Assert.Equal((double)width / height, (double)_document.Width / _document.Height, 1);
        Assert.Equal((255, 255), (Seen(0, 0), Seen(_document.Width - 1, _document.Height - 1)));
        Assert.Equal((0, 0), (_viewModel.StraightenAngle, _viewModel.Display.PreviewAngle));

        _document.History.Undo();
        Assert.Equal((width, height), (_document.Width, _document.Height));
        _viewModel.StraightenAngle = 60;
        Assert.Equal(45, _viewModel.StraightenAngle);
        Use(RasterToolKind.Brush);
        Assert.Equal(0, _viewModel.Display.PreviewAngle);
    }

    [Fact]
    public async Task Shadow_and_outline_are_seen_while_choosing_and_are_one_step()
    {
        _dialogs.DialogAnswers[typeof(TextToolViewModel)] = vm => new TextRequest("HH", ((TextToolViewModel)vm).FontFamily, 60, true, false, Colors.Red);
        await _viewModel.AddTextAsync(10, 10);
        var layer = _document.Layers[1];
        _dialogs.DialogAnswers[typeof(LayerEffectsViewModel)] = vm =>
        {
            var dialog = (LayerEffectsViewModel)vm;
            Assert.False(dialog.CoversAll);
            Assert.NotNull(layer.Effects!.Shadow);
            dialog.HasOutline = true;
            Assert.NotNull(layer.Effects.Outline);
            dialog.Preview = false;
            Assert.Null(layer.Effects);
            return null;
        };
        await _viewModel.EditEffectsCommand.ExecuteAsync(null);
        Assert.Null(layer.Effects);
        Assert.Equal(1, _document.History.UndoCount);

        _dialogs.DialogAnswers[typeof(LayerEffectsViewModel)] = vm => ((LayerEffectsViewModel)vm).Effects;
        await _viewModel.EditEffectsCommand.ExecuteAsync(null);
        var chosen = layer.Effects;
        Assert.NotNull(chosen!.Shadow);
        Assert.Equal(2, _document.History.UndoCount);
        Assert.Equal(chosen.Shadow.Color, new LayerEffectsViewModel(chosen, 100, false).Effects!.Shadow!.Color);

        _dialogs.DialogAnswers[typeof(LayerEffectsViewModel)] = _ => new LayerEffects(null, null);
        await _viewModel.EditEffectsCommand.ExecuteAsync(null);
        Assert.Null(layer.Effects);
        _document.History.Undo();
        Assert.Equal(chosen, layer.Effects);
    }

    [Fact]
    public async Task The_soft_edge_changes_the_current_selection_and_undo_brings_its_value_back()
    {
        Use(RasterToolKind.RectangleSelect);
        Drag(0, 0, 100, 100);
        _viewModel.SelectionSoftness = 20;
        for (var i = 0; i < 200 && _document.Selection!.Softness != 20; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.InRange((int)_document.Selection!.At(103, 50), 1, 127);
        Assert.Equal(1, _document.History.UndoCount);
        _document.History.Undo();
        Assert.Null(_document.Selection);
    }

    [Fact]
    public void Selection_modes_deselect_and_undo()
    {
        Use(RasterToolKind.RectangleSelect);
        Drag(0, 0, 50, 50);
        Drag(100, 0, 150, 50, KeyModifiers.Shift);
        Assert.Equal(new Core.Raster.PixelRect(0, 0, 150, 50), _document.Selection!.Bounds);

        Use(RasterToolKind.EllipseSelect);
        Drag(100, 0, 150, 50, KeyModifiers.Alt);
        Assert.Equal(0, _document.Selection!.At(125, 25));

        _viewModel.DeselectCommand.Execute(null);
        Assert.Null(_document.Selection);
        _document.History.Undo();
        Assert.NotNull(_document.Selection);

        _viewModel.InvertSelectionCommand.Execute(null);
        Assert.Equal(255, _document.Selection!.At(190, 90));
    }

    [Fact]
    public void Lasso_and_click_without_drag_deselects()
    {
        Use(RasterToolKind.Lasso);
        _input.PointerPressed(new CanvasPointer(10, 10, false, KeyModifiers.None, 1));
        _input.PointerMoved(new CanvasPointer(90, 10, false, KeyModifiers.None, 0), true);
        _input.PointerMoved(new CanvasPointer(90, 90, false, KeyModifiers.None, 0), true);
        _input.PointerReleased(new CanvasPointer(10, 90, false, KeyModifiers.None, 0));
        Assert.Equal(255, _document.Selection!.At(70, 30));
        Assert.Equal(0, _document.Selection.At(20, 70));

        _input.PointerPressed(new CanvasPointer(150, 50, false, KeyModifiers.None, 1));
        _input.PointerReleased(new CanvasPointer(150, 50, false, KeyModifiers.None, 0));
        Assert.Null(_document.Selection);
    }

    [Fact]
    public async Task Fill_and_eyedropper()
    {
        _viewModel.Foreground = Colors.Blue;
        await _viewModel.FillAtAsync(5, 5);
        Assert.Equal((0, 0, 255, 255), At(150, 90));

        _viewModel.PickColor(10, 10, background: true);
        Assert.Equal(Colors.Blue, _viewModel.Background);
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public async Task Clear_selection_and_move_selected_pixels()
    {
        _viewModel.SelectAllCommand.Execute(null);
        _viewModel.ClearSelectionCommand.Execute(null);
        Assert.Equal(0, At(100, 50).A);
        _document.History.Undo();

        Use(RasterToolKind.RectangleSelect);
        Drag(0, 0, 20, 20);
        await _viewModel.MoveContentAsync(_document.Layers[0], 100, 0);

        Assert.Equal(0, At(10, 10).A);
        Assert.Equal(255, At(110, 10).A);
        Assert.Equal(new Core.Raster.PixelRect(100, 0, 20, 20), _document.Selection!.Bounds);
        _document.History.Undo();
        Assert.Equal(255, At(10, 10).A);
        Assert.Equal(new Core.Raster.PixelRect(0, 0, 20, 20), _document.Selection!.Bounds);
    }

    [Fact]
    public async Task Move_whole_layer()
    {
        await _viewModel.MoveContentAsync(_document.Layers[0], 50, 0);

        Assert.Equal(0, At(10, 10).A);
        Assert.Equal(255, At(60, 10).A);
    }

    [Fact]
    public async Task Crop_with_keyboard_and_ratio()
    {
        Use(RasterToolKind.Crop);
        _viewModel.CropRatio = _viewModel.CropRatios.Single(r => r.Value == "1:1");
        Drag(10, 10, 70, 40);
        Assert.True(_viewModel.HasCropFrame);

        _viewModel.ApplyCropCommand.Execute(null);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        for (var i = 0; i < 100 && _document.Width == 200; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Equal((60, 60), (_document.Width, _document.Height));
        _document.History.Undo();
        Assert.Equal((200, 100), (_document.Width, _document.Height));
    }

    [Fact]
    public void Shape_tool_draws_on_release()
    {
        Use(RasterToolKind.Shape);
        _viewModel.Foreground = Colors.Lime;
        _viewModel.ShapeFilled = true;

        Drag(10, 10, 60, 60);

        Assert.Equal((0, 255, 0, 255), At(35, 35));
        Assert.Equal((255, 255, 255, 255), At(80, 80));
    }

    [Fact]
    public async Task Text_tool_rasterizes_the_text()
    {
        _dialogs.DialogAnswers[typeof(TextToolViewModel)] = vm =>
            new TextRequest("HH", ((TextToolViewModel)vm).FontFamily, 60, true, false, Colors.Black);

        await _viewModel.AddTextAsync(10, 10);

        Assert.Equal(["Background", "HH"], _document.Layers.Select(l => l.Name));
        Assert.Equal((255, 255, 255, 255), At(20, 40));
        Assert.Contains(Enumerable.Range(10, 80), x => _document.Layers[1].Pixels.Pixels[(40 * Pixels.Stride) + (x * 4) + 3] > 200);
        Assert.Equal(1, _document.History.UndoCount);
        _document.History.Undo();
        Assert.Single(_document.Layers);
    }

    [Fact]
    public async Task Text_near_the_edge_is_brought_inside()
    {
        _dialogs.DialogAnswers[typeof(TextToolViewModel)] = vm =>
            new TextRequest("HHH", ((TextToolViewModel)vm).FontFamily, 30, true, false, Colors.Black);

        await _viewModel.AddTextAsync(195, 95);

        var (_, x, y) = RasterOps.Extract(_document.Layers[1].Pixels, null)!.Value;
        Assert.InRange(x, 100, 175);
        Assert.InRange(y, 60, 90);
    }

    [Fact]
    public void A_stroke_cut_off_by_undo_or_a_new_press_stays_in_the_history()
    {
        Use(RasterToolKind.Brush);
        _viewModel.Foreground = Colors.Red;

        _input.PointerPressed(new CanvasPointer(20, 20, false, KeyModifiers.None, 1));
        _input.PointerPressed(new CanvasPointer(120, 50, false, KeyModifiers.None, 1));
        Assert.Equal(1, _document.History.UndoCount);

        _viewModel.Undo();
        Assert.Equal((255, 255, 255, 255), At(120, 50));
        Assert.Equal((255, 0, 0, 255), At(20, 20));
        _viewModel.Undo();
        Assert.Equal((255, 255, 255, 255), At(20, 20));

        _input.PointerPressed(new CanvasPointer(20, 20, false, KeyModifiers.None, 1));
        _viewModel.FinishPendingWork();
        Assert.True(_document.IsDirty);
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public async Task Undo_and_layer_edits_wait_for_an_operation_that_is_running()
    {
        _viewModel.AddLayerCommand.Execute(null);
        _viewModel.ScopeIndex = 1;
        var working = _viewModel.RotateClockwiseCommand.ExecuteAsync(null);

        _viewModel.Undo();
        _viewModel.AddLayerCommand.Execute(null);
        _viewModel.DeleteLayerCommand.Execute(null);
        await working;

        Assert.Equal(2, _document.Layers.Count);
        Assert.Equal(2, _document.History.UndoCount);
    }

    [Fact]
    public async Task Nudging_is_one_undo_step_and_erases_nothing_on_the_way()
    {
        Use(RasterToolKind.RectangleSelect);
        Drag(0, 0, 20, 20);
        var steps = _document.History.UndoCount;

        for (var i = 0; i < 5; i++)
        {
            await _viewModel.MoveContentAsync(_document.Layers[0], 10, 0, isNudge: true);
        }

        Assert.Equal(steps + 1, _document.History.UndoCount);
        Assert.Equal(new Core.Raster.PixelRect(50, 0, 20, 20), _document.Selection!.Bounds);
        Assert.Equal(255, At(30, 10).A);
        Assert.Equal(0, At(10, 10).A);
        _viewModel.Undo();
        Assert.Equal(255, At(10, 10).A);
        Assert.Equal(new Core.Raster.PixelRect(0, 0, 20, 20), _document.Selection!.Bounds);
    }

    [Fact]
    public async Task The_selection_follows_the_image_and_comes_back_on_undo()
    {
        Use(RasterToolKind.RectangleSelect);
        Drag(0, 0, 50, 20);

        await _viewModel.FlipHorizontalCommand.ExecuteAsync(null);
        Assert.Equal(new Core.Raster.PixelRect(150, 0, 50, 20), _document.Selection!.Bounds);
        await _viewModel.RotateClockwiseCommand.ExecuteAsync(null);
        Assert.Equal(new Core.Raster.PixelRect(80, 150, 20, 50), _document.Selection!.Bounds);
        await _viewModel.RotateCounterClockwiseCommand.ExecuteAsync(null);
        await _viewModel.Rotate180Command.ExecuteAsync(null);
        Assert.Equal(new Core.Raster.PixelRect(0, 80, 50, 20), _document.Selection!.Bounds);
        await _viewModel.CropAsync(new Core.Raster.PixelRect(0, 0, 100, 100));
        Assert.Null(_document.Selection);

        _viewModel.Undo();
        Assert.Equal(new Core.Raster.PixelRect(0, 80, 50, 20), _document.Selection!.Bounds);
    }

    [Fact]
    public void Right_button_does_not_paint()
    {
        Use(RasterToolKind.Brush);
        _input.PointerPressed(new CanvasPointer(20, 20, true, KeyModifiers.None, 1));
        _input.PointerReleased(new CanvasPointer(20, 20, true, KeyModifiers.None, 0));

        Assert.Equal(0, _document.History.UndoCount);
    }

    [Fact]
    public void The_crop_frame_starts_whole_and_its_edges_and_inside_can_be_dragged()
    {
        Use(RasterToolKind.Crop);
        Assert.False(_viewModel.HasCropFrame);

        Drag(200, 50, 150, 50);
        Assert.True(_viewModel.HasCropFrame);
        Drag(75, 0, 75, 40);
        Drag(75, 70, 95, 60);
        _viewModel.ApplyCropCommand.Execute(null);

        Assert.True(SpinWait.SpinUntil(() => _document.Width != 200, 5000));
        Assert.Equal((150, 60), (_document.Width, _document.Height));
    }

    [Fact]
    public void A_ratio_holds_at_the_edge_of_the_image()
    {
        Use(RasterToolKind.Crop);
        _viewModel.CropRatio = _viewModel.CropRatios.Single(r => r.Value == "16:9");
        Drag(189, 100, 200, 100);
        _viewModel.ApplyCropCommand.Execute(null);

        Assert.True(SpinWait.SpinUntil(() => _document.Width != 200, 5000));
        Assert.Equal((178, 100), (_document.Width, _document.Height));
    }

    [Fact]
    public async Task Copy_cut_and_paste_make_a_new_layer_in_place()
    {
        Use(RasterToolKind.RectangleSelect);
        Drag(10, 10, 40, 30);

        await _viewModel.CutCommand.ExecuteAsync(null);
        Assert.Equal(0, At(20, 20).A);
        await _viewModel.PasteCommand.ExecuteAsync(null);

        Assert.Equal(2, _document.Layers.Count);
        Assert.Equal((10, 10), RasterOps.Extract(_document.Layers[1].Pixels, null) is { } p ? (p.X, p.Y) : default);
        Assert.Equal(RasterToolKind.Move, _viewModel.ActiveTool);

        _dialogs.Clipboard = new ClipboardContent(null);
        await _viewModel.PasteCommand.ExecuteAsync(null);
        Assert.Equal(2, _document.Layers.Count);
        Assert.Contains("clipboard", _viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_picture_becomes_a_layer_that_fits_and_can_be_resized()
    {
        var file = Path.Combine(_dir, "big.png");
        var big = new PixelBuffer(800, 200);
        big.Fill(0, 0, 255, 255);
        ImageExporter.Export(big, null, file, new ExportOptions(ExportFormat.Png), TestContext.Current.CancellationToken);
        _dialogs.Pictures = [file];

        await _viewModel.AddPictureCommand.ExecuteAsync(null);

        Assert.Equal(["Background", "big"], _document.Layers.Select(l => l.Name));
        var placed = RasterOps.Extract(_document.Layers[1].Pixels, null)!.Value;
        Assert.Equal((0, 25, 200, 50), (placed.X, placed.Y, placed.Pixels.Width, placed.Pixels.Height));

        Assert.Same(_document.Layers[0], _viewModel.SelectedLayer);
        _viewModel.SelectedLayer = _document.Layers[1];
        _dialogs.DialogAnswers[typeof(ResizeViewModel)] = _ => new ResizeRequest(100, 26, ResampleMethod.Nearest);
        await _viewModel.ResizeLayerCommand.ExecuteAsync(null);
        placed = RasterOps.Extract(_document.Layers[1].Pixels, null)!.Value;
        Assert.Equal((50, 37, 100, 26), (placed.X, placed.Y, placed.Pixels.Width, placed.Pixels.Height));
        _viewModel.Undo();
        _viewModel.Undo();
        Assert.Single(_document.Layers);
    }

    [Fact]
    public async Task An_adjustment_that_changes_nothing_leaves_no_undo_step()
    {
        _dialogs.DialogAnswers[typeof(AdjustmentViewModel)] = vm => ((AdjustmentViewModel)vm).Values;

        await _viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.Levels);

        Assert.Equal(0, _document.History.UndoCount);
        Assert.Equal((255, 255, 255, 255), At(50, 50));
    }

    [Fact]
    public async Task Adjustments_apply_as_one_undo_step_or_restore_when_cancelled()
    {
        await _viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.Invert);
        Assert.Equal((0, 0, 0, 255), At(50, 50));
        Assert.Equal(1, _document.History.UndoCount);
        _document.History.Undo();

        await _viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.BrightnessContrast);
        Assert.Equal((255, 255, 255, 255), At(50, 50));
        Assert.Equal(0, _document.History.UndoCount);

        _dialogs.DialogAnswers[typeof(AdjustmentViewModel)] = _ => new double[] { -50, 0 };
        await _viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.BrightnessContrast);
        Assert.InRange(At(50, 50).R, 185, 195);
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public void Adjustment_dialog_lists_sliders_and_resets()
    {
        var dialog = new AdjustmentViewModel(AdjustmentKind.Levels);
        var changes = 0;
        dialog.Changed += (_, _) => changes++;

        dialog.Parameters[0].Value = 40;
        dialog.ResetCommand.Execute(null);

        Assert.Equal(5, dialog.Parameters.Count);
        Assert.Equal([0, 255, 1, 0, 255], dialog.Values);
        Assert.Equal(2, changes);
        Assert.Equal("Levels", dialog.Title);
    }

    [Fact]
    public void Tool_keys_switch_tools_and_colors()
    {
        var e = new KeyEventArgs { Key = Key.E, KeyModifiers = KeyModifiers.None };
        _input.KeyDown(e);
        Assert.Equal(RasterToolKind.Eraser, _viewModel.ActiveTool);
        Assert.True(e.Handled);

        _viewModel.Foreground = Colors.Red;
        _input.KeyDown(new KeyEventArgs { Key = Key.X });
        Assert.Equal(Colors.Red, _viewModel.Background);

        _viewModel.BrushSize = 20;
        _input.KeyDown(new KeyEventArgs { Key = Key.OemCloseBrackets });
        Assert.True(_viewModel.BrushSize > 20);
    }
}
