using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.App.Tests;

/// <summary>Folders and several layers at once in the layers panel, with a locked photo below.</summary>
public sealed class LayerFolderTests : IDisposable
{
    private const int Width = 40;
    private const int Height = 30;

    private readonly RasterDocument _document = RasterDocument.CreateBlank("Test", Width, Height, "Photo", (255, 255, 255, 255));
    private readonly RasterDocumentViewModel _viewModel;
    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-folders-vm-").FullName;

    public LayerFolderTests()
    {
        Localizer.Instance.SetLanguage("en");
        foreach (var name in new[] { "One", "Two", "Three" })
        {
            var layer = new RasterLayer(name, PixelBuffer.Empty(Width, Height));
            var recorder = new PixelEditRecorder(_document, layer);
            recorder.Touch(new PixelRect(10, 10, 5, 5));
            PixelCopy.Write(layer.Pixels, new PixelRect(10, 10, 5, 5), Enumerable.Repeat((byte)255, 100).ToArray());
            _document.Add(layer);
        }

        _document.Layers[0].IsLocked = true;
        _viewModel = new RasterDocumentViewModel(_document, _dir, new FakeDialogs());
    }

    public void Dispose()
    {
        _viewModel.Close();
        Directory.Delete(_dir, recursive: true);
    }

    private RasterItem Item(string name) => _document.Tree.All().Single(n => n.Item.Name == name).Item;

    private string Shown => string.Join(" ", _viewModel.Rows.Select(r => new string('-', r.Depth) + r.Item.Name));

    private void Select(params string[] names) => _viewModel.Select([.. names.Select(Item)]);

    private void Group(params string[] names)
    {
        Select(names);
        _viewModel.GroupCommand.Execute(null);
    }

    [Fact]
    public void Several_layers_are_grouped_folded_and_ungrouped()
    {
        Group("One", "Three");

        Assert.Equal("Folder 1 -Three -One Two Photo", Shown);
        Assert.Equal("Folder 1", _viewModel.SelectedFolder!.Name);

        _viewModel.ToggleExpandedCommand.Execute(_viewModel.Rows[0]);
        Assert.Equal("Folder 1 Two Photo", Shown);

        _viewModel.UngroupCommand.Execute(null);
        Assert.Equal("Three One Two Photo", Shown);
        Assert.Equal(["One", "Three"], _viewModel.SelectedItems.Select(i => i.Name).Order());

        _document.History.Undo();
        _document.History.Undo();
        Assert.Equal("Three Two One Photo", Shown);
        Assert.Equal(["One", "Three"], _viewModel.SelectedItems.Select(i => i.Name).Order());
    }

    [Fact]
    public void Layers_are_dragged_in_and_out_and_folders_nest()
    {
        Group("One");
        Assert.True(_viewModel.DropItems([Item("Two")], Item("Folder 1"), DropPlace.Inside));
        Assert.Equal("Three Folder 1 -Two -One Photo", Shown);

        Group("Two");
        Assert.Equal("Three Folder 1 -Folder 2 --Two -One Photo", Shown);

        Assert.False(_viewModel.DropItems([Item("Folder 1")], Item("Folder 2"), DropPlace.Inside));
        Assert.True(_viewModel.DropItems([Item("Two")], Item("Photo"), DropPlace.Below));
        Assert.Equal("Three Folder 1 -Folder 2 -One Photo Two", Shown);
        _document.History.Undo();
        Assert.Equal("Three Folder 1 -Folder 2 --Two -One Photo", Shown);
    }

    [Fact]
    public void Nothing_goes_in_or_out_of_a_locked_folder()
    {
        Group("One", "Two");
        Item("Folder 1").IsLocked = true;

        Assert.False(_viewModel.DropItems([Item("Three")], Item("Folder 1"), DropPlace.Inside));
        Assert.False(_viewModel.DropItems([Item("One")], Item("Three"), DropPlace.Above));
        Assert.Contains("Folder 1", _viewModel.StatusMessage, StringComparison.Ordinal);

        Select("One");
        _viewModel.DeleteLayerCommand.Execute(null);
        Assert.Equal(5, _document.Tree.All().Count());

        _viewModel.AddLayerCommand.Execute(null);
        Assert.DoesNotContain(_viewModel.SelectedLayer!, _document.Tree.Find(Item("Folder 1"))!.Children.Select(n => n.Item));
        Assert.True(_viewModel.DropItems([Item("Folder 1")], Item("Photo"), DropPlace.Below));
    }

    [Fact]
    public async Task A_folder_moves_with_all_it_has_and_a_locked_layer_stops_it()
    {
        Group("One", "Two");
        ((RasterFolder)Item("Folder 1")).Mask = LayerMask.Filled(Width, Height, 100);
        await _viewModel.MoveContentAsync(_viewModel.MovableItems(), 3, 0);

        foreach (var name in new[] { "One", "Two" })
        {
            var pixels = ((RasterLayer)Item(name)).Pixels;
            Assert.Equal((0, 255), (pixels.Pixels[(12 * pixels.Stride) + (12 * 4) + 3], pixels.Pixels[(12 * pixels.Stride) + (17 * 4) + 3]));
        }

        Assert.Equal([255, 255, 255, 100], ((RasterFolder)Item("Folder 1")).Mask!.Coverage[..4]);
        Assert.Equal("Folder 1", _viewModel.SelectedItem!.Name);

        Select("Folder 1", "Photo");
        Assert.Empty(_viewModel.MovableItems());
        Assert.Contains("locked", _viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Eye_padlock_opacity_and_blend_are_for_all_that_is_chosen()
    {
        Select("One", "Two");
        _viewModel.ToggleVisibleCommand.Execute(_viewModel.Rows.Single(r => r.Item.Name == "One"));
        Assert.Equal((false, false, true), (Item("One").IsVisible, Item("Two").IsVisible, Item("Three").IsVisible));
        _document.History.Undo();
        Assert.True(Item("One").IsVisible && Item("Two").IsVisible);

        _viewModel.SelectedOpacity = 40;
        _viewModel.SelectedOpacity = 30;
        Assert.Equal((0.3, 0.3), (Item("One").Opacity, Item("Two").Opacity));
        _document.History.Undo();
        Assert.Equal((1.0, 1.0), (Item("One").Opacity, Item("Two").Opacity));

        Select("Photo");
        Assert.False(_viewModel.CanChangeLook);
        _viewModel.SelectedOpacity = 10;
        Assert.Equal((1.0, 100.0), (Item("Photo").Opacity, _viewModel.SelectedOpacity));
    }

    [Fact]
    public void A_copy_of_a_folder_is_another_folder()
    {
        Group("One", "Two");
        _viewModel.DuplicateLayerCommand.Execute(null);

        Assert.Equal("Three Folder 1 copy -Two -One Folder 1 -Two -One Photo", Shown);
        Assert.Equal(_document.Tree.All().Count(), _document.Tree.All().Select(n => n.Item.Id).Distinct().Count());
        Assert.Equal("Folder 1 copy", _viewModel.SelectedItem!.Name);
    }

    [Fact]
    public void Tools_that_paint_ask_for_a_layer_and_hiding_works_on_the_folder()
    {
        Group("One", "Two");
        Assert.Null(_viewModel.PaintableLayer());
        Assert.Contains("folder", _viewModel.StatusMessage, StringComparison.Ordinal);

        _viewModel.SelectedTool = _viewModel.Tools.First(t => t.Kind == RasterToolKind.Hide);
        ICanvasInputHandler input = _viewModel;
        var at = new CanvasPointer(12, 12, false, Avalonia.Input.KeyModifiers.None, 1);
        input.PointerPressed(at);
        input.PointerReleased(at);

        Assert.True(_viewModel.SelectedFolder!.HasMask);
        Assert.False(((RasterLayer)Item("One")).HasMask);
        _viewModel.BringBackHiddenCommand.Execute(null);
        Assert.False(_viewModel.SelectedFolder.HasMask);
    }

    [Fact]
    public async Task Rows_have_a_small_picture_that_follows_the_changes()
    {
        await _viewModel.DrawThumbnailsAsync();
        Assert.All(_viewModel.Rows, r => Assert.NotNull(r.Thumbnail));
        var before = _viewModel.Rows[0].Thumbnail;

        Select("Three");
        await _viewModel.MoveContentAsync(_viewModel.MovableItems(), -10, 0);
        await _viewModel.DrawThumbnailsAsync();
        Assert.NotSame(before, _viewModel.Rows[0].Thumbnail);
    }
}
