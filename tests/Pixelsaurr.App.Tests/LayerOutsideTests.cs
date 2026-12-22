using System.IO.Compression;
using System.Text.Json.Nodes;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.Tests;

/// <summary>A layer moved partly out of the canvas keeps all of it, also after saving and opening the project again.</summary>
public sealed class LayerOutsideTests : IDisposable
{
    private const int Width = 40;
    private const int Height = 24;

    private readonly FakeDialogs _dialogs = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-outside-").FullName;
    private readonly ProjectSerializer _serializer = new(new SkiaRasterCodec(), "test");
    private RasterDocument _document = new("Test", Width, Height);
    private RasterDocumentViewModel _viewModel;

    public LayerOutsideTests()
    {
        Localizer.Instance.SetLanguage("en");
        _document.Layers.Add(new RasterLayer("Photo", Picture(Width, Height)));
        _viewModel = new RasterDocumentViewModel(_document, _dir, _dialogs);
    }

    private RasterLayer Layer => _document.Layers[0];

    public void Dispose()
    {
        _viewModel.Close();
        Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Every pixel different and solid, so that one out of place is noticed.</summary>
    private static PixelBuffer Picture(int width, int height)
    {
        var buffer = new PixelBuffer(width, height);
        for (var i = 0; i < width * height; i++)
        {
            (buffer.Pixels[i * 4], buffer.Pixels[(i * 4) + 1], buffer.Pixels[(i * 4) + 2], buffer.Pixels[(i * 4) + 3]) =
                ((byte)(i % width * 5), (byte)(i / width * 9), (byte)(i * 7), 255);
        }

        return buffer;
    }

    private async Task<string> SaveAsync()
    {
        var path = Path.Combine(_dir, "project.pixelsaurr");
        await _serializer.SaveAsync(ProjectSerializer.CreateSnapshot(_document), path, TestContext.Current.CancellationToken);
        return path;
    }

    private void Open(string path)
    {
        _viewModel.Close();
        _document = Assert.IsType<RasterDocument>(_serializer.Load(path, _dir));
        _viewModel = new RasterDocumentViewModel(_document, _dir, _dialogs);
    }

    private async Task ReopenAsync() => Open(await SaveAsync());

    [Theory]
    [InlineData(15, 0)]
    [InlineData(-15, 0)]
    [InlineData(0, 9)]
    [InlineData(-7, -11)]
    [InlineData(30, 20)]
    [InlineData(500, 0)]
    [InlineData(-3, 900)]
    public async Task What_is_outside_comes_back_after_saving_and_opening(int dx, int dy)
    {
        var original = Layer.Pixels.Clone();
        await _viewModel.MoveContentAsync(Layer, dx, dy);
        Assert.NotEqual(original.Pixels, Layer.Pixels.Pixels);

        await ReopenAsync();
        await _viewModel.MoveContentAsync(Layer, -dx, -dy);

        Assert.Equal(original.Pixels, Layer.Pixels.Pixels);
        Assert.Empty(Layer.Outside);
    }

    [Fact]
    public async Task Several_moves_with_saves_in_between_lose_nothing()
    {
        var original = Layer.Pixels.Clone();
        foreach (var (dx, dy) in new[] { (30, 5), (-50, 10), (-25, -40), (60, 3), (-15, 22) })
        {
            await _viewModel.MoveContentAsync(Layer, dx, dy);
            await ReopenAsync();
        }

        Assert.Equal(original.Pixels, Layer.Pixels.Pixels);
        Assert.Empty(Layer.Outside);
    }

    [Fact]
    public async Task What_is_painted_after_moving_stays_with_the_layer()
    {
        var original = Layer.Pixels.Clone();
        await _viewModel.MoveContentAsync(Layer, 10, 0);
        _viewModel.PaintPath(Selections.Rectangle(0, 0, 4, 4), new SKPaint(), "Paint", SKColors.Red, 1);
        await _viewModel.MoveContentAsync(Layer, -10, 0);

        Assert.Equal(original.Pixels, Layer.Pixels.Pixels);
        await ReopenAsync();
        await _viewModel.MoveContentAsync(Layer, 10, 0);
        Assert.Equal((byte)255, Layer.Pixels.Pixels[2]);
        Assert.Equal((byte)0, Layer.Pixels.Pixels[1]);
    }

    [Fact]
    public async Task Selected_pixels_moved_over_the_edge_are_kept_too()
    {
        _viewModel.SetSelection(Selections.FromPath(Selections.Rectangle(0, 0, 10, 10), Width, Height), "Select");
        var expected = RasterOps.Extract(Layer.Pixels, _document.Selection)!.Value.Pixels;
        await _viewModel.MoveContentAsync(Layer, -6, 0);
        _viewModel.SetSelection(null, "Deselect");

        await ReopenAsync();
        await _viewModel.MoveContentAsync(Layer, 6, 0);
        var back = RasterOps.Extract(Layer.Pixels, Selections.FromPath(Selections.Rectangle(0, 0, 10, 10), Width, Height))!.Value.Pixels;
        Assert.Equal(expected.Pixels, back.Pixels);
    }

    [Fact]
    public async Task Undo_and_redo_take_the_outside_along()
    {
        var original = Layer.Pixels.Clone();
        await _viewModel.MoveContentAsync(Layer, 25, 0);
        _viewModel.Undo();
        Assert.Empty(Layer.Outside);
        Assert.Equal(original.Pixels, Layer.Pixels.Pixels);
        _viewModel.Redo();
        await ReopenAsync();
        await _viewModel.MoveContentAsync(Layer, -25, 0);
        Assert.Equal(original.Pixels, Layer.Pixels.Pixels);
    }

    [Theory]
    [InlineData("RotateClockwise")]
    [InlineData("RotateCounterClockwise")]
    [InlineData("Rotate180")]
    [InlineData("FlipHorizontal")]
    [InlineData("FlipVertical")]
    public async Task Turning_the_image_turns_what_is_outside(string command)
    {
        // Each one with where (-12, -5) points to once everything is turned.
        var (turn, back, dx, dy) = command switch
        {
            "RotateClockwise" => (_viewModel.RotateClockwiseCommand, (Func<PixelBuffer, PixelBuffer>)(b => RasterTransforms.Rotate(b, RotateAngle.Clockwise90)), 5, -12),
            "RotateCounterClockwise" => (_viewModel.RotateCounterClockwiseCommand, b => RasterTransforms.Rotate(b, RotateAngle.CounterClockwise90), -5, 12),
            "Rotate180" => (_viewModel.Rotate180Command, b => RasterTransforms.Rotate(b, RotateAngle.Half), 12, 5),
            "FlipHorizontal" => (_viewModel.FlipHorizontalCommand, RasterTransforms.FlipHorizontal, 12, -5),
            _ => (_viewModel.FlipVerticalCommand, RasterTransforms.FlipVertical, -12, 5),
        };
        var expected = back(Layer.Pixels);
        await _viewModel.MoveContentAsync(Layer, 12, 5);
        await turn.ExecuteAsync(null);

        await _viewModel.MoveContentAsync(Layer, dx, dy);
        Assert.Equal(expected.Pixels, Layer.Pixels.Pixels);
        Assert.Empty(Layer.Outside);
    }

    [Fact]
    public async Task A_larger_canvas_shows_it_and_a_trimmed_side_loses_it()
    {
        await _viewModel.MoveContentAsync(Layer, 15, 0);
        _dialogs.DialogAnswers[typeof(CanvasSizeViewModel)] = _ => new CanvasSizeRequest(Width + 10, Height, 0, 0, CanvasFill.Transparent);
        await _viewModel.CanvasSizeCommand.ExecuteAsync(null);
        Assert.Equal(255, Layer.Pixels.Pixels[((Width + 9) * 4) + 3]);
        Assert.Equal((Width + 10, 5), (Layer.Outside.Single().X, Layer.Outside.Single().Pixels.Width));

        _dialogs.DialogAnswers[typeof(CanvasSizeViewModel)] = _ => new CanvasSizeRequest(Width, Height, 0, 0, CanvasFill.Transparent);
        await _viewModel.CanvasSizeCommand.ExecuteAsync(null);
        Assert.Empty(Layer.Outside);
    }

    [Fact]
    public async Task Resizing_the_image_resizes_the_outside_without_gaps()
    {
        await _viewModel.MoveContentAsync(Layer, 15, 7);
        _dialogs.DialogAnswers[typeof(ResizeViewModel)] = _ => new ResizeRequest(Width * 2, Height * 2, ResampleMethod.Nearest);
        await _viewModel.ResizeImageCommand.ExecuteAsync(null);
        await _viewModel.MoveContentAsync(Layer, -30, -14);

        Assert.Empty(Layer.Outside);
        Assert.All(Enumerable.Range(0, Width * 2 * Height * 2), i => Assert.Equal(255, Layer.Pixels.Pixels[(i * 4) + 3]));
    }

    [Fact]
    public async Task Merging_down_keeps_what_both_layers_have_outside()
    {
        var original = Layer.Pixels.Clone();
        _viewModel.AddLayerCommand.Execute(null);
        await _viewModel.MoveContentAsync(Layer, 15, 0);
        _viewModel.SelectedLayer = _document.Layers[1];
        await _viewModel.MergeDownCommand.ExecuteAsync(null);
        await _viewModel.MoveContentAsync(Layer, -15, 0);

        Assert.Equal(original.Pixels, Layer.Pixels.Pixels);
    }

    [Fact]
    public async Task An_adjustment_reaches_the_outside_in_the_same_undo_step()
    {
        var original = Layer.Pixels.Clone();
        await _viewModel.MoveContentAsync(Layer, 15, 0);
        var steps = _document.History.UndoCount;
        await _viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.Invert);
        Assert.Equal(steps + 1, _document.History.UndoCount);
        await _viewModel.MoveContentAsync(Layer, -15, 0);
        for (var i = 0; i < original.Pixels.Length; i += 4)
        {
            Assert.Equal(255 - original.Pixels[i], Layer.Pixels.Pixels[i]);
        }

        _viewModel.Undo();
        _viewModel.Undo();
        await _viewModel.MoveContentAsync(Layer, -15, 0);
        Assert.Equal(original.Pixels, Layer.Pixels.Pixels);
    }

    [Fact]
    public async Task A_picture_made_larger_than_the_canvas_is_kept_whole()
    {
        _dialogs.DialogAnswers[typeof(ResizeViewModel)] = _ => new ResizeRequest(Width * 3, Height * 3, ResampleMethod.Nearest);
        await _viewModel.ResizeLayerCommand.ExecuteAsync(null);
        await ReopenAsync();
        var content = LayerPieces.Content(Layer)!;
        Assert.Equal((-Width, -Height, Width * 3, Height * 3), (content.X, content.Y, content.Pixels.Width, content.Pixels.Height));

        _dialogs.DialogAnswers[typeof(ResizeViewModel)] = _ => new ResizeRequest(Width, Height, ResampleMethod.Nearest);
        await _viewModel.ResizeLayerCommand.ExecuteAsync(null);
        Assert.Equal(Picture(Width, Height).Pixels, Layer.Pixels.Pixels);
    }

    [Fact]
    public async Task Moving_a_little_costs_a_thin_strip()
    {
        await _viewModel.MoveContentAsync(Layer, 2, 1);
        Assert.Equal((Width * 1) + (2 * (Height - 1)), Layer.Outside.Sum(p => p.Pixels.Width * p.Pixels.Height));
    }

    [Fact]
    public async Task Projects_from_before_open_the_same_and_older_versions_find_what_they_expect()
    {
        await _viewModel.MoveContentAsync(Layer, 15, 0);
        var visible = Layer.Pixels.Clone();
        var path = await SaveAsync();

        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("manifest.json")!;
            JsonNode manifest;
            using (var stream = entry.Open())
            {
                manifest = JsonNode.Parse(stream)!;
            }

            var layer = manifest["raster"]!["layers"]![0]!.AsObject();
            Assert.Equal(3, manifest["formatVersion"]!.GetValue<int>());
            Assert.True(layer.Remove("outside"));
            entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
            writer.Write(manifest.ToJsonString());
        }

        Open(path);
        Assert.Equal(visible.Pixels, Layer.Pixels.Pixels);
        Assert.Empty(Layer.Outside);
    }

    [Fact]
    public async Task While_it_is_dragged_the_screen_shows_what_comes_back_in()
    {
        await _viewModel.MoveContentAsync(Layer, 30, 0);
        await ReopenAsync();
        var shown = Compositor.Flatten([.. LayerPieces.States(Layer, -30, 0)], Width, Height);
        Assert.Equal(Picture(Width, Height).Pixels, shown.Pixels);
    }
}
