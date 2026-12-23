using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.Tests;

public sealed class RasterDocumentViewModelTests : IDisposable
{
    private readonly FakeDialogs _dialogs = new();
    private readonly RasterDocument _document = RasterDocument.CreateBlank("Test", 40, 20, "Background", (255, 255, 255, 255));
    private readonly RasterDocumentViewModel _viewModel;
    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-raster-vm-").FullName;

    public RasterDocumentViewModelTests()
    {
        Localizer.Instance.SetLanguage("en");
        _viewModel = new RasterDocumentViewModel(_document, _dir, _dialogs);
    }

    public void Dispose()
    {
        _viewModel.Close();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Layer_panel_lists_top_layer_first_and_follows_selection()
    {
        _viewModel.AddLayerCommand.Execute(null);

        Assert.Equal(["Layer 2", "Background"], _viewModel.Rows.Select(r => r.Item.Name));
        Assert.Same(_document.Layers[1], _viewModel.SelectedLayer);
    }

    [Fact]
    public void Duplicate_delete_and_reorder_are_undoable()
    {
        _viewModel.DuplicateLayerCommand.Execute(null);
        Assert.Equal("Background copy", _document.Layers[1].Name);
        Assert.NotSame(_document.Layers[0].Pixels, _document.Layers[1].Pixels);

        _viewModel.MoveLayerDownCommand.Execute(null);
        Assert.Equal("Background copy", _document.Layers[0].Name);

        _viewModel.DeleteLayerCommand.Execute(null);
        Assert.Single(_document.Layers);
        Assert.False(_viewModel.DeleteLayerCommand.CanExecute(null));

        _document.History.Undo();
        _document.History.Undo();
        _document.History.Undo();
        Assert.Equal(["Background"], _document.Layers.Select(l => l.Name));
    }

    [Fact]
    public void Opacity_slider_drag_is_one_undo_step()
    {
        _viewModel.SelectedOpacity = 80;
        _viewModel.SelectedOpacity = 60;
        _viewModel.SelectedOpacity = 40;

        Assert.Equal(0.4, _document.Layers[0].Opacity, 6);
        Assert.Equal(1, _document.History.UndoCount);

        _document.History.Undo();
        Assert.Equal(1, _document.Layers[0].Opacity);
        Assert.Equal(100, _viewModel.SelectedOpacity);
    }

    [Fact]
    public void Blend_mode_visibility_and_lock_are_undoable()
    {
        var layer = _document.Layers[0];
        _viewModel.SelectedBlend = _viewModel.BlendModes.Single(b => b.Value == BlendMode.Screen);
        _viewModel.ToggleVisibleCommand.Execute(_viewModel.Rows[0]);
        _viewModel.ToggleLockedCommand.Execute(_viewModel.Rows[0]);

        Assert.Equal((BlendMode.Screen, false, true), (layer.BlendMode, layer.IsVisible, layer.IsLocked));

        _document.History.Undo();
        _document.History.Undo();
        _document.History.Undo();
        Assert.Equal((BlendMode.Normal, true, false), (layer.BlendMode, layer.IsVisible, layer.IsLocked));
    }

    [Fact]
    public async Task Merge_down_and_flatten_replace_layers_and_undo()
    {
        _viewModel.AddLayerCommand.Execute(null);
        _document.Layers[1].Pixels.Fill(0, 0, 255, 255);
        _viewModel.SelectedBlend = _viewModel.BlendModes.Single(b => b.Value == BlendMode.Multiply);

        await _viewModel.MergeDownCommand.ExecuteAsync(null);

        var merged = Assert.Single(_document.Layers);
        Assert.Equal("Background", merged.Name);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, merged.Pixels.Pixels[..4]);

        _document.History.Undo();
        Assert.Equal(2, _document.Layers.Count);

        await _viewModel.FlattenCommand.ExecuteAsync(null);
        Assert.Single(_document.Layers);
    }

    [Fact]
    public async Task Merging_or_deleting_never_loses_locked_or_hidden_layers()
    {
        _viewModel.AddLayerCommand.Execute(null);
        _document.Layers[1].IsLocked = true;
        await _viewModel.MergeDownCommand.ExecuteAsync(null);
        _viewModel.DeleteLayerCommand.Execute(null);
        Assert.Equal(2, _document.Layers.Count);
        Assert.Contains("locked", _viewModel.StatusMessage, StringComparison.Ordinal);

        _document.Layers[1].IsLocked = false;
        _document.Layers[0].IsVisible = false;
        await _viewModel.MergeDownCommand.ExecuteAsync(null);
        Assert.Equal(2, _document.Layers.Count);
        Assert.Contains("hidden", _viewModel.StatusMessage, StringComparison.Ordinal);

        await _viewModel.FlattenCommand.ExecuteAsync(null);
        Assert.Single(_document.Layers);
        Assert.Contains("Hidden layers", _viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Export_does_not_propose_the_name_of_the_original_photo()
    {
        var photo = Path.Combine(_dir, "beach.JPEG");
        var suggested = new List<string>();
        _dialogs.OnPickExport = suggested.Add;
        _document.Title = "beach";
        _document.SourceFile = photo;

        _dialogs.DialogAnswers[typeof(ExportImageViewModel)] = _ => new ExportOptions(ExportFormat.Jpeg);
        await _viewModel.ExportCommand.ExecuteAsync(null);
        _dialogs.DialogAnswers[typeof(ExportImageViewModel)] = _ => new ExportOptions(ExportFormat.Png);
        await _viewModel.ExportCommand.ExecuteAsync(null);

        Assert.Equal(["beach edited", "beach"], suggested);
    }

    [Fact]
    public async Task Rotate_resize_and_canvas_size_change_the_document_size()
    {
        await _viewModel.RotateClockwiseCommand.ExecuteAsync(null);
        Assert.Equal((20, 40), (_document.Width, _document.Height));

        _dialogs.DialogAnswers[typeof(ResizeViewModel)] = _ => new ResizeRequest(10, 20, ResampleMethod.Bilinear);
        await _viewModel.ResizeImageCommand.ExecuteAsync(null);
        Assert.Equal((10, 20), (_document.Width, _document.Height));

        _dialogs.DialogAnswers[typeof(CanvasSizeViewModel)] = _ => new CanvasSizeRequest(30, 20, 0, 0, CanvasFill.Transparent);
        await _viewModel.CanvasSizeCommand.ExecuteAsync(null);
        Assert.Equal((30, 20), (_document.Width, _document.Height));
        Assert.Equal(0, _document.Layers[0].Pixels.Pixels[(29 * 4) + 3]);

        _document.History.Undo();
        _document.History.Undo();
        _document.History.Undo();
        Assert.Equal((40, 20), (_document.Width, _document.Height));
        Assert.Equal("Background", _viewModel.SelectedLayer?.Name);
    }

    [Fact]
    public async Task Export_writes_the_chosen_format()
    {
        _dialogs.DialogAnswers[typeof(ExportImageViewModel)] = _ => new ExportOptions(ExportFormat.WebP, Lossless: true);
        _dialogs.ExportPath = Path.Combine(_dir, "salida.webp");

        await _viewModel.ExportCommand.ExecuteAsync(null);

        var result = ImageImporter.Import(_dialogs.ExportPath);
        Assert.Equal((40, 20), (result.Width, result.Height));
        Assert.Contains("salida.webp", _viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelled_dialogs_change_nothing()
    {
        await _viewModel.ResizeImageCommand.ExecuteAsync(null);
        await _viewModel.ExportCommand.ExecuteAsync(null);

        Assert.Equal(0, _document.History.UndoCount);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Export_dialog_shows_only_relevant_options()
    {
        var dialog = new ExportImageViewModel(hasMetadata: true, hasTransparency: true);

        dialog.Format = dialog.Formats.Single(f => f.Value == ExportFormat.Jpeg);
        Assert.True(dialog.ShowQuality && dialog.ShowAlphaWarning && dialog.ShowMetadata && !dialog.ShowLossless);

        dialog.Format = dialog.Formats.Single(f => f.Value == ExportFormat.WebP);
        dialog.Lossless = true;
        Assert.False(dialog.ShowQuality);
        Assert.True(dialog.ShowLossless);

        dialog.Format = dialog.Formats.Single(f => f.Value == ExportFormat.Bmp);
        Assert.False(dialog.ShowMetadata);
    }

    [Fact]
    public void Resize_dialog_keeps_aspect_ratio()
    {
        var dialog = new ResizeViewModel("t", 6000, 4000, showMethod: true) { Width = 3000 };

        Assert.Equal(2000, dialog.Height);

        dialog.KeepAspect = false;
        dialog.Height = 100;
        Assert.Equal(3000, dialog.Width);
    }
}
