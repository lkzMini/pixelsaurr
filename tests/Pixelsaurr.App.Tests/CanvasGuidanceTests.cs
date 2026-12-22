using Avalonia.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.Tests;

/// <summary>What the image and illustration editors say and offer to someone who never edited a picture.</summary>
public sealed class CanvasGuidanceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pixelsaurr-guidance-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;
    private readonly MainWindowViewModel _main;
    private readonly string _photo;

    public CanvasGuidanceTests()
    {
        Localizer.Instance.SetLanguage("en");
        var environment = new Dictionary<string, string> { ["HOME"] = _root };
        _services = new AppServices(new AppPaths(k => environment.GetValueOrDefault(k), isWindows: false), new SkiaRasterCodec(), new FakeAudio().Platform);
        _main = new MainWindowViewModel(_services, _dialogs);
        _photo = Path.Combine(_root, "photo.png");
        using var bitmap = new SKBitmap(8, 6);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(_photo, data.ToArray());
    }

    public void Dispose()
    {
        _services.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task An_opened_photo_says_where_to_start_until_a_tool_is_chosen()
    {
        await _main.OpenPathAsync(_photo);
        var image = Assert.IsType<RasterDocumentViewModel>(_main.ActiveDocument);
        Assert.StartsWith("Choose on the right what you want to do.", image.NextStep, StringComparison.Ordinal);

        image.StartToolCommand.Execute(RasterToolKind.Crop);
        Assert.Equal(RasterToolKind.Crop, image.ActiveTool);
        Assert.StartsWith("Drag the edges or corners", image.NextStep, StringComparison.Ordinal);

        var blank = Assert.IsType<RasterDocumentViewModel>(_main.AddDocument(RasterDocument.CreateBlank("New", 8, 8, "Background", null)));
        Assert.StartsWith("The image is empty.", blank.NextStep, StringComparison.Ordinal);
        blank.AddLayerCommand.Execute(null);
        Assert.StartsWith("Drag to paint", blank.NextStep, StringComparison.Ordinal);
    }

    [Fact]
    public void The_illustration_hint_follows_what_is_selected()
    {
        var document = VectorDocument.CreateBlank("Drawing", Artboard.Presets[2], "Layer 1");
        var viewModel = Assert.IsType<VectorDocumentViewModel>(_main.AddDocument(document));
        Assert.StartsWith("The page is empty.", viewModel.NextStep, StringComparison.Ordinal);

        var a = new VectorShape("A", new RectangleGeometry(10, 10));
        var b = new VectorShape("B", new TextGeometry("Hi", "Inter", 20));
        document.LayerAt(0).Children.Add(a);
        document.LayerAt(0).Children.Add(b);
        document.NotifySceneChanged();

        viewModel.SetSelection([a]);
        Assert.StartsWith("Drag to move it", viewModel.NextStep, StringComparison.Ordinal);
        viewModel.SetSelection([b]);
        Assert.StartsWith("Double-click to change the words.", viewModel.NextStep, StringComparison.Ordinal);
        viewModel.SetSelection([a, b]);
        Assert.StartsWith("Several objects", viewModel.NextStep, StringComparison.Ordinal);
        viewModel.GroupCommand.Execute(null);
        Assert.StartsWith("This is a group", viewModel.NextStep, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pictures_dropped_on_the_canvas_are_added_and_elsewhere_are_opened()
    {
        var image = RasterDocument.CreateBlank("New", 20, 20, "Background", null);
        _main.AddDocument(image);

        await _main.DropPathsAsync([_photo], overCanvas: true);
        Assert.Equal(["Background", "photo"], image.Layers.Select(l => l.Name));
        Assert.Single(_main.Documents);

        var drawing = VectorDocument.CreateBlank("Drawing", Artboard.Presets[2], "Layer 1");
        _main.AddDocument(drawing);
        await _main.DropPathsAsync([_photo], overCanvas: true);
        Assert.IsType<ImageGeometry>(Assert.IsType<VectorShape>(Assert.Single(drawing.LayerAt(0).Children)).Geometry);

        await _main.DropPathsAsync([_photo], overCanvas: false);
        Assert.Equal(3, _main.Documents.Count());
        Assert.Equal("photo", _main.ActiveDocument!.Document.Title);
    }

    [Fact]
    public async Task Saving_explains_how_to_share_and_the_next_change_clears_the_message()
    {
        var viewModel = _main.AddDocument(RasterDocument.CreateBlank("New", 20, 20, "Background", null));
        _dialogs.SavePath = Path.Combine(_root, "holiday.pixelsaurr");

        await _main.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Saved as “holiday.pixelsaurr”, to keep editing in Pixelsaurr. To share it, press “Export”.", viewModel.StatusMessage);

        ((RasterDocumentViewModel)viewModel).AddLayerCommand.Execute(null);
        Assert.Empty(viewModel.StatusMessage);
    }

    [Fact]
    public void Every_export_format_says_what_it_is_for()
    {
        var image = new ExportImageViewModel(false, true);
        foreach (var format in image.Formats)
        {
            image.Format = format;
            Assert.DoesNotContain("ExportHelp", image.FormatHelp, StringComparison.Ordinal);
        }

        var drawing = new VectorExportViewModel(false, Artboard.Presets[0], null);
        Assert.True(drawing.IsPng);
        foreach (var format in drawing.Formats)
        {
            drawing.Format = format;
            Assert.DoesNotContain("ExportHelp", drawing.FormatHelp, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Ctrl+C")]
    [InlineData("Ctrl+X")]
    [InlineData("Ctrl+V")]
    public void Copy_and_paste_in_a_text_field_belong_to_the_field(string gesture) =>
        Assert.True(KeyRouting.BelongsToTextFields(KeyGesture.Parse(gesture)));
}
