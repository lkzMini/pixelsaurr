using Avalonia.Input;
using Avalonia.Media;
using Lienzo.App.Controls;
using Lienzo.App.Services;
using Lienzo.App.ViewModels;
using Lienzo.Core.Documents;
using Lienzo.Imaging;

namespace Lienzo.App.Tests;

public sealed class RasterToolTests : IDisposable
{
    private readonly FakeDialogs _dialogs = new();
    private readonly RasterDocument _document = RasterDocument.CreateBlank("Prueba", 200, 100, "Fondo", (255, 255, 255, 255));
    private readonly RasterDocumentViewModel _viewModel;
    private readonly IRasterInputHandler _input;
    private readonly string _dir = Directory.CreateTempSubdirectory("lienzo-tools-").FullName;

    public RasterToolTests()
    {
        Localizer.Instance.SetLanguage("es");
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
        Assert.Equal("La capa está bloqueada.", _viewModel.StatusMessage);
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

        Assert.Contains(Enumerable.Range(10, 80), x => At(x, 40).R < 50);
        Assert.Equal(1, _document.History.UndoCount);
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
        Assert.Equal("Niveles", dialog.Title);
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
