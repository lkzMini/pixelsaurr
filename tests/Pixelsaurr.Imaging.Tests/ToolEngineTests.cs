using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public class ToolEngineTests
{
    private static RasterDocument Blank(int w, int h, (byte R, byte G, byte B, byte A) fill) =>
        RasterDocument.CreateBlank("t", w, h, "Background", fill);

    private static (int R, int G, int B, int A) At(PixelBuffer b, int x, int y)
    {
        var i = (y * b.Stride) + (x * 4);
        return (b.Pixels[i + 2], b.Pixels[i + 1], b.Pixels[i], b.Pixels[i + 3]);
    }

    [Fact]
    public void Brush_stroke_paints_only_near_the_path_and_undoes_by_tiles()
    {
        var document = Blank(1024, 1024, (255, 255, 255, 255));
        var layer = document.Layers[0];
        var recorder = new PixelEditRecorder(document, layer);
        using (var stroke = new PaintStroke(recorder, null, SKColors.Red, 1, erase: false))
        {
            stroke.LineTo(100, 100, 20, 1);
            stroke.LineTo(200, 100, 20, 1);
        }

        Assert.Equal((255, 0, 0, 255), At(layer.Pixels, 150, 100));
        Assert.Equal((255, 255, 255, 255), At(layer.Pixels, 150, 120));
        var command = recorder.Finish("paint")!;
        Assert.Equal(1, command.TileCount);

        document.History.Record(command);
        document.History.Undo();
        Assert.Equal((255, 255, 255, 255), At(layer.Pixels, 150, 100));
    }

    [Fact]
    public void Overlapping_dabs_do_not_build_up_beyond_the_stroke_opacity()
    {
        var document = Blank(64, 64, (255, 255, 255, 255));
        var recorder = new PixelEditRecorder(document, document.Layers[0]);
        using var stroke = new PaintStroke(recorder, null, SKColors.Black, 0.5, erase: false);

        for (var i = 0; i < 10; i++)
        {
            stroke.Dab(32, 32, 16, 1);
        }

        Assert.InRange(At(document.Layers[0].Pixels, 32, 32).R, 126, 129);
    }

    [Fact]
    public void Soft_brush_fades_toward_the_edge()
    {
        var document = Blank(64, 64, (0, 0, 0, 0));
        var recorder = new PixelEditRecorder(document, document.Layers[0]);
        using var stroke = new PaintStroke(recorder, null, SKColors.Blue, 1, erase: false);

        stroke.Dab(32, 32, 40, 0);

        var pixels = document.Layers[0].Pixels;
        Assert.True(At(pixels, 32, 32).A > 250);
        Assert.InRange(At(pixels, 42, 32).A, 60, 200);
        Assert.Equal(0, At(pixels, 53, 32).A);
    }

    [Fact]
    public void Eraser_and_selection_limit_the_stroke()
    {
        var document = Blank(100, 100, (10, 20, 30, 255));
        var selection = Selections.FromPath(Selections.Rectangle(0, 0, 50, 100), 100, 100);
        var recorder = new PixelEditRecorder(document, document.Layers[0]);
        using (var stroke = new PaintStroke(recorder, selection, SKColors.Black, 1, erase: true))
        {
            stroke.LineTo(10, 50, 30, 1);
            stroke.LineTo(90, 50, 30, 1);
        }

        Assert.Equal(0, At(document.Layers[0].Pixels, 30, 50).A);
        Assert.Equal((30, 20, 10, 255), At(document.Layers[0].Pixels, 70, 50));
    }

    [Fact]
    public void Shape_path_fills_with_color()
    {
        var document = Blank(50, 50, (0, 0, 0, 0));
        var recorder = new PixelEditRecorder(document, document.Layers[0]);
        using var stroke = new PaintStroke(recorder, null, new SKColor(0, 255, 0, 128), 1, erase: false);
        using var path = Selections.Rectangle(10, 10, 30, 30);
        using var paint = new SKPaint { Style = SKPaintStyle.Fill };

        stroke.DrawPath(path, paint);

        var inside = At(document.Layers[0].Pixels, 20, 20);
        Assert.InRange(inside.A, 127, 129);
        Assert.InRange(inside.G, 127, 129);
        Assert.Equal(0, At(document.Layers[0].Pixels, 40, 40).A);
    }

    [Fact]
    public void Selections_combine_invert_and_translate()
    {
        using var left = Selections.Rectangle(0, 0, 50, 100);
        using var middle = Selections.Rectangle(25, 0, 75, 100);
        var a = Selections.Combine(null, left, SelectionMode.Replace, 100, 100)!;

        Assert.Equal(new PixelRect(0, 0, 75, 100), Selections.Combine(a, middle, SelectionMode.Add, 100, 100)!.Bounds);
        Assert.Equal(new PixelRect(0, 0, 25, 100), Selections.Combine(a, middle, SelectionMode.Subtract, 100, 100)!.Bounds);
        Assert.Equal(new PixelRect(25, 0, 25, 100), Selections.Combine(a, middle, SelectionMode.Intersect, 100, 100)!.Bounds);
        Assert.Equal(new PixelRect(50, 0, 50, 100), Selections.Invert(a, 100, 100)!.Bounds);
        Assert.Equal(new PixelRect(10, 5, 50, 95), Selections.Translate(a, 10, 5, 100, 100)!.Bounds);
        Assert.Null(Selections.Combine(a, left, SelectionMode.Subtract, 100, 100));
        Assert.Equal(255, Selections.All(10, 10).At(9, 9));
    }

    [Fact]
    public void Holes_of_a_selection_survive_what_comes_next()
    {
        var hole = Selections.Invert(Selections.FromPath(Selections.Rectangle(40, 40, 60, 60), 100, 100), 100, 100)!;
        using var corner = Selections.Rectangle(0, 0, 10, 10);

        var smaller = Selections.Combine(hole, corner, SelectionMode.Subtract, 100, 100)!;
        var moved = Selections.Translate(hole, 5, 0, 100, 100)!;

        Assert.Equal((0, 0, 255), (smaller.At(50, 50), smaller.At(5, 5), smaller.At(80, 80)));
        Assert.Equal((0, 255), (moved.At(62, 50), moved.At(42, 50)));
        Assert.Equal(255, Selections.Invert(hole, 100, 100)!.At(50, 50));
    }

    [Fact]
    public void A_lasso_that_crosses_itself_selects_everything_it_surrounds()
    {
        using var twice = Selections.Polygon([new(10, 10), new(90, 10), new(90, 90), new(10, 90), new(10, 10), new(90, 10), new(90, 90), new(10, 90)]);

        var selection = Selections.Combine(null, twice, SelectionMode.Replace, 100, 100)!;

        Assert.Equal(255, selection.At(50, 50));
        Assert.Equal(255, Selections.Translate(selection, 1, 0, 100, 100)!.At(50, 50));
    }

    [Fact]
    public void Moving_twice_starts_from_the_original_pixels()
    {
        var buffer = new PixelBuffer(30, 10);
        buffer.Fill(10, 20, 30, 255);
        var selection = Selections.FromPath(Selections.Rectangle(0, 0, 5, 5), 30, 10)!;
        var mover = new LayerMover();

        var once = mover.Move(buffer, [], selection, 10, 0);
        var twice = mover.Move(once.Pixels, once.Outside, once.Selection, 10, 0);

        Assert.Equal((30, 20, 10, 255), At(twice.Pixels, 12, 2));
        Assert.Equal((30, 20, 10, 255), At(twice.Pixels, 22, 2));
        Assert.Equal(0, At(twice.Pixels, 2, 2).A);
        Assert.Equal(new PixelRect(20, 0, 5, 5), twice.Selection!.Bounds);
        Assert.Same(once.Origin, twice.Origin);
    }

    [Fact]
    public void What_a_move_takes_over_the_edge_comes_back()
    {
        var buffer = new PixelBuffer(20, 10);
        buffer.Fill(10, 20, 30, 255);
        var mover = new LayerMover();

        var away = mover.Move(buffer, [], null, 15, 0);
        var back = mover.Move(away.Pixels, away.Outside, null, -15, 0);
        Assert.Equal(buffer.Pixels, back.Pixels.Pixels);

        mover.Forget(away.Pixels);
        back = mover.Move(away.Pixels, away.Outside, null, -15, 0);
        Assert.Equal(buffer.Pixels, back.Pixels.Pixels);
        Assert.Empty(back.Outside);
    }

    [Fact]
    public void Extract_cuts_to_what_is_painted()
    {
        var buffer = new PixelBuffer(20, 10);
        Assert.Null(RasterOps.Extract(buffer, null));
        for (var x = 4; x < 9; x++)
        {
            buffer.Pixels[(3 * buffer.Stride) + (x * 4) + 3] = 255;
        }

        var all = RasterOps.Extract(buffer, null)!.Value;
        var part = RasterOps.Extract(buffer, Selections.FromPath(Selections.Rectangle(0, 0, 6, 10), 20, 10))!.Value;

        Assert.Equal((4, 3, 5, 1), (all.X, all.Y, all.Pixels.Width, all.Pixels.Height));
        Assert.Equal((4, 3, 2, 1), (part.X, part.Y, part.Pixels.Width, part.Pixels.Height));
    }

    [Fact]
    public void Ellipse_selection_has_antialiased_edge()
    {
        using var ellipse = Selections.Ellipse(0, 0, 100, 100);
        var selection = Selections.FromPath(ellipse, 100, 100)!;

        Assert.Equal(255, selection.At(50, 50));
        Assert.Equal(0, selection.At(2, 2));
        Assert.Contains(selection.Mask, m => m is > 0 and < 255);
    }

    [Fact]
    public void Flood_fill_respects_tolerance_and_contiguity()
    {
        var buffer = new PixelBuffer(30, 10);
        buffer.Fill(200, 200, 200, 255);
        for (var y = 0; y < 10; y++)
        {
            var i = (y * buffer.Stride) + (10 * 4);
            buffer.Pixels[i] = buffer.Pixels[i + 1] = buffer.Pixels[i + 2] = 0;
        }

        buffer.Pixels[((5 * 30) + 2) * 4] = 190;

        var (mask, bounds) = RasterOps.FloodRegion(buffer, 0, 0, 0, contiguous: true);
        Assert.Equal(new PixelRect(0, 0, 10, 10), bounds);
        Assert.Equal(0, mask[(5 * 30) + 2]);

        (mask, _) = RasterOps.FloodRegion(buffer, 0, 0, 16, contiguous: true);
        Assert.Equal(255, mask[(5 * 30) + 2]);

        (_, bounds) = RasterOps.FloodRegion(buffer, 0, 0, 16, contiguous: false);
        Assert.Equal(new PixelRect(0, 0, 30, 10), bounds);
    }

    [Fact]
    public void Eyedropper_samples_the_composite()
    {
        var bottom = new PixelBuffer(4, 4);
        bottom.Fill(0, 0, 255, 255);
        var top = new PixelBuffer(4, 4);
        top.Fill(255, 0, 0, 255);

        var color = RasterOps.Sample([new LayerState(bottom, true, 1, BlendMode.Normal), new LayerState(top, true, 0.5, BlendMode.Normal)], 4, 4, 1, 1);

        Assert.InRange(color!.Value.Red, 126, 129);
        Assert.InRange(color.Value.Blue, 126, 129);
        Assert.Null(RasterOps.Sample([], 4, 4, 9, 9));
    }

    [Fact]
    public void Move_selected_cuts_and_pastes_at_offset()
    {
        var buffer = new PixelBuffer(20, 10);
        buffer.Fill(0, 0, 255, 255);
        var selection = Selections.FromPath(Selections.Rectangle(0, 0, 5, 5), 20, 10)!;

        var moved = RasterOps.MoveSelected(buffer, selection, 10, 2);

        Assert.Equal(0, At(moved, 2, 2).A);
        Assert.Equal((255, 0, 0, 255), At(moved, 12, 4));
        Assert.Equal((255, 0, 0, 255), At(moved, 8, 8));
    }

    [Fact]
    public void Layer_offset_previews_a_move_in_the_composite()
    {
        var layer = new PixelBuffer(10, 10);
        layer.Pixels[((2 * 10) + 2) * 4 + 3] = 255;

        var flat = Compositor.Flatten([new LayerState(layer, true, 1, BlendMode.Normal, 3, 4)], 10, 10);

        Assert.Equal(255, At(flat, 5, 6).A);
        Assert.Equal(0, At(flat, 2, 2).A);
    }

    [Theory]
    [InlineData(AdjustmentKind.Invert, new double[0], 100, 155)]
    [InlineData(AdjustmentKind.BrightnessContrast, new double[] { 0, 0 }, 100, 100)]
    [InlineData(AdjustmentKind.Exposure, new double[] { 0, 1 }, 100, 100)]
    [InlineData(AdjustmentKind.Exposure, new double[] { 1, 1 }, 100, 138)]
    [InlineData(AdjustmentKind.Levels, new double[] { 0, 255, 1, 0, 255 }, 100, 100)]
    [InlineData(AdjustmentKind.Levels, new double[] { 50, 150, 1, 0, 255 }, 100, 128)]
    [InlineData(AdjustmentKind.BrightnessContrast, new double[] { 100, 0 }, 100, 228)]
    public void Tone_tables_match_reference_values(AdjustmentKind kind, double[] values, int input, int expected) =>
        Assert.InRange(Adjustments.Table(kind, values)[input], expected - 1, expected + 1);

    [Theory]
    [InlineData(AdjustmentKind.Grayscale, new double[0])]
    [InlineData(AdjustmentKind.HueSaturation, new double[] { 0, -100, 0 })]
    public void Desaturation_gives_equal_channels(AdjustmentKind kind, double[] values)
    {
        var (source, target, rect) = Region(10, 200, 30);

        Adjustments.Apply(kind, values, source, target, rect, null);

        var p = At(target, 5, 5);
        Assert.InRange(p.R - p.G, -1, 1);
        Assert.InRange(p.G - p.B, -1, 1);
        Assert.Equal(255, p.A);
    }

    [Fact]
    public void Hue_rotation_of_180_turns_red_into_cyan()
    {
        var (source, target, rect) = Region(255, 0, 0);

        Adjustments.Apply(AdjustmentKind.HueSaturation, [180, 0, 0], source, target, rect, null);

        var p = At(target, 5, 5);
        Assert.True(p.R < 40 && p.G > 60 && p.B > 60, p.ToString());
    }

    [Fact]
    public void Blur_and_sharpen_keep_a_flat_color_and_respect_the_selection()
    {
        var (source, target, rect) = Region(40, 120, 200, size: 300);
        var half = Selections.FromPath(Selections.Rectangle(0, 0, 150, 300), 300, 300);

        Adjustments.Apply(AdjustmentKind.GaussianBlur, [10], source, target, rect, half);
        Assert.Equal((40, 120, 200, 255), At(target, 0, 0));
        Assert.Equal((40, 120, 200, 255), At(target, 299, 299));

        Adjustments.Apply(AdjustmentKind.Sharpen, [200, 3], source, target, rect, null);
        Assert.Equal((40, 120, 200, 255), At(target, 150, 150));
    }

    [Fact]
    public void Inverting_a_selection_changes_only_selected_pixels_in_premultiplied_space()
    {
        var (source, target, rect) = Region(100, 100, 100, size: 20);
        var left = Selections.FromPath(Selections.Rectangle(0, 0, 10, 20), 20, 20);

        Adjustments.Apply(AdjustmentKind.Invert, [], source, target, rect, left);

        Assert.Equal((155, 155, 155, 255), At(target, 5, 5));
        Assert.Equal((100, 100, 100, 255), At(target, 15, 5));
    }

    [Fact]
    public void Adjustment_is_cancellable()
    {
        var (source, target, rect) = Region(1, 2, 3, size: 512);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => Adjustments.Apply(AdjustmentKind.GaussianBlur, [20], source, target, rect, null, cancel.Token));
    }

    [Fact]
    public void Region_undo_restores_the_previewed_pixels()
    {
        var document = Blank(600, 300, (100, 100, 100, 255));
        var layer = document.Layers[0];
        var rect = new PixelRect(100, 50, 300, 200);
        var before = new PixelBuffer(rect.Width, rect.Height, PixelCopy.Read(layer.Pixels, rect));

        Adjustments.Apply(AdjustmentKind.Invert, [], before, layer.Pixels, rect, null);
        var command = PixelEditCommand.FromRegion(document, layer, rect, before, 0, "invert");
        document.History.Record(command);

        Assert.Equal(2, command.TileCount);
        Assert.Equal((155, 155, 155, 255), At(layer.Pixels, 200, 100));
        document.History.Undo();
        Assert.Equal((100, 100, 100, 255), At(layer.Pixels, 200, 100));
        document.History.Redo();
        Assert.Equal((155, 155, 155, 255), At(layer.Pixels, 399, 249));
        Assert.Equal((100, 100, 100, 255), At(layer.Pixels, 400, 250));
    }

    private static (PixelBuffer Source, PixelBuffer Target, PixelRect Rect) Region(byte r, byte g, byte b, int size = 10)
    {
        var source = new PixelBuffer(size, size);
        source.Fill(b, g, r, 255);
        return (source, source.Clone(), new PixelRect(0, 0, size, size));
    }
}
