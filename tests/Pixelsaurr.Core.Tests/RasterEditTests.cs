using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Core.Tests;

public class RasterEditTests
{
    private static void Paint(PixelBuffer buffer, PixelRect rect, byte value)
    {
        for (var y = rect.Y; y < rect.Bottom; y++)
        {
            Array.Fill(buffer.Pixels, value, (y * buffer.Stride) + (rect.X * 4), rect.Width * 4);
        }
    }

    [Fact]
    public void Paint_undo_on_a_24_megapixel_layer_stores_only_touched_tiles()
    {
        var document = RasterDocument.CreateBlank("Large", 6000, 4000, "Background", (255, 255, 255, 255));
        var layer = document.Layers[0];
        var original = (byte[])layer.Pixels.Pixels.Clone();
        var recorder = new PixelEditRecorder(document, layer);

        // A brush stroke 300 px long crossing a tile boundary at x = 256 and y = 256.
        var stroke = new PixelRect(100, 200, 300, 120);
        recorder.Touch(stroke);
        Paint(layer.Pixels, stroke, 7);
        var command = recorder.Finish("Doc_Brush")!;
        document.History.Record(command);

        Assert.Equal(4, command.TileCount);
        const long tileBytes = TileGrid.TileSize * TileGrid.TileSize * 4;
        Assert.Equal(2 * 4 * tileBytes, command.EstimatedBytes);
        Assert.True(command.EstimatedBytes < layer.Pixels.ByteCount / 40, "undo data (2 MB) must be a small fraction of the 96 MB layer");

        document.History.Undo();
        Assert.Equal(original, layer.Pixels.Pixels);

        document.History.Redo();
        Assert.Equal(7, layer.Pixels.Pixels[(250 * layer.Pixels.Stride) + (300 * 4)]);
        Assert.Equal(255, layer.Pixels.Pixels[(250 * layer.Pixels.Stride) + (500 * 4)]);
    }

    [Fact]
    public void Edge_tiles_are_clipped_to_the_image()
    {
        var document = RasterDocument.CreateBlank("Edge", 300, 260, "Background", null);
        var recorder = new PixelEditRecorder(document, document.Layers[0]);

        recorder.Touch(new PixelRect(280, 258, 100, 100));
        Paint(document.Layers[0].Pixels, new PixelRect(280, 258, 20, 2), 9);
        var command = recorder.Finish("Doc_Brush")!;

        Assert.Equal(1, command.TileCount);
        Assert.Equal(44 * 4 * 4 * 2, command.EstimatedBytes);
    }

    [Fact]
    public void Undo_notifies_the_changed_area()
    {
        var document = RasterDocument.CreateBlank("Notice", 600, 600, "Background", null);
        var recorder = new PixelEditRecorder(document, document.Layers[0]);
        recorder.Touch(new PixelRect(10, 10, 5, 5));
        document.History.Record(recorder.Finish("Doc_Brush")!);
        var changes = new List<PixelRect>();
        document.PixelsChanged += (_, e) => changes.Add(e.Rect);

        document.History.Undo();

        Assert.Equal(new PixelRect(0, 0, 256, 256), Assert.Single(changes));
    }

    [Fact]
    public void Nothing_touched_records_nothing()
    {
        var document = RasterDocument.CreateBlank("Nothing", 10, 10, "Background", null);

        Assert.Null(new PixelEditRecorder(document, document.Layers[0]).Finish("Doc_Brush"));
    }

    [Fact]
    public void Revert_restores_a_cancelled_preview()
    {
        var document = RasterDocument.CreateBlank("Preview", 100, 100, "Background", (10, 20, 30, 255));
        var layer = document.Layers[0];
        var original = (byte[])layer.Pixels.Pixels.Clone();
        var recorder = new PixelEditRecorder(document, layer);

        recorder.Touch(layer.Pixels.Width == 100 ? new PixelRect(0, 0, 100, 100) : default);
        Paint(layer.Pixels, new PixelRect(0, 0, 100, 100), 200);
        recorder.Revert();

        Assert.Equal(original, layer.Pixels.Pixels);
    }

    [Fact]
    public void Replace_layers_swaps_stack_and_size_and_undoes()
    {
        var document = RasterDocument.CreateBlank("Rotate", 40, 20, "Background", null);
        var before = document.Layers.ToList();
        var rotated = new RasterLayer("Background", new PixelBuffer(20, 40));

        document.History.Execute(new ReplaceLayersCommand(document, [new LayerNode(rotated)], 20, 40, "Doc_Rotate"));

        Assert.Equal((20, 40), (document.Width, document.Height));
        Assert.Same(rotated, Assert.Single(document.Layers));
        Assert.Equal(rotated.Pixels.ByteCount, document.History.TotalBytes);

        document.History.Undo();

        Assert.Equal((40, 20), (document.Width, document.Height));
        Assert.Equal(before, document.Layers);
    }

    [Fact]
    public void Replace_layers_rejects_mismatched_sizes()
    {
        var document = RasterDocument.CreateBlank("Bad", 10, 10, "Background", null);

        Assert.Throws<ArgumentException>(() => document.Arrange([new LayerNode(new RasterLayer("x", new PixelBuffer(5, 5)))], 10, 10));
    }

    [Theory]
    [InlineData(0, 0, 1, 1, new[] { 0 })]
    [InlineData(255, 255, 2, 2, new[] { 0, 1, 3, 4 })]
    [InlineData(-50, -50, 1000, 1000, new[] { 0, 1, 2, 3, 4, 5 })]
    [InlineData(600, 0, 10, 10, new int[0])]
    public void Tiles_in_rect(int x, int y, int w, int h, int[] expected) =>
        Assert.Equal(expected, new TileGrid(600, 300).TilesIn(new PixelRect(x, y, w, h)));

    [Fact]
    public void Viewport_zoom_keeps_the_point_under_the_cursor()
    {
        var viewport = new Viewport();
        viewport.Set(1, 10, 20);
        var before = viewport.ToImage(300, 200);

        viewport.ZoomAt(4, 300, 200);

        Assert.Equal(before, viewport.ToImage(300, 200));
        Assert.Equal(4, viewport.Zoom);
    }

    [Fact]
    public void Viewport_fit_centers_and_never_enlarges()
    {
        var viewport = new Viewport();

        viewport.Fit(1000, 800, 6000, 4000, margin: 0);
        Assert.Equal(1000.0 / 6000, viewport.Zoom, 6);
        Assert.Equal(400, viewport.OffsetY + (4000 * viewport.Zoom / 2), 0);

        viewport.Fit(1000, 800, 100, 100);
        Assert.Equal(1, viewport.Zoom);
        Assert.True(viewport.IsPlaced);
    }

    [Fact]
    public void Zoom_steps_go_through_100_percent()
    {
        Assert.Equal(1, Viewport.NextStep(0.8));
        Assert.Equal(1, Viewport.PreviousStep(1.2));
        Assert.Equal(Viewport.MaxZoom, Viewport.NextStep(Viewport.MaxZoom));
    }
}
