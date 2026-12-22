using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public class LayerMaskTests
{
    private const int Width = 300;
    private const int Height = 80;

    /// <summary>A red layer whose left half is hidden, over nothing.</summary>
    private static RasterDocument HalfHidden()
    {
        var document = RasterDocument.CreateBlank("t", Width, Height, "b", (0, 0, 255, 255));
        using var half = Selections.Rectangle(0, 0, 150, Height);
        document.Layers[0].Mask = LayerMask.Hiding(null, Selections.FromPath(half, Width, Height)!);
        return document;
    }

    private static int Alpha(RasterLayer layer, int x, int y)
    {
        var (width, height) = (layer.Pixels.Width, layer.Pixels.Height);
        return Compositor.Flatten([.. LayerPieces.States(layer)], width, height).Pixels[(((y * width) + x) * 4) + 3];
    }

    [Fact]
    public void What_is_hidden_is_not_seen_and_the_tiles_agree()
    {
        var document = HalfHidden();
        var layer = document.Layers[0];
        Assert.Equal((0, 255), (Alpha(layer, 140, 40), Alpha(layer, 160, 40)));
        layer.Opacity = 0.5;
        Assert.InRange(Alpha(layer, 160, 40), 127, 128);
        layer.IsMaskOn = false;
        Assert.InRange(Alpha(layer, 140, 40), 127, 128);
    }

    [Fact]
    public void A_stroke_hides_and_another_brings_back()
    {
        var document = RasterDocument.CreateBlank("t", Width, Height, "b", (0, 0, 255, 255));
        var layer = document.Layers[0];
        layer.Mask = LayerMask.Filled(Width, Height, 255);
        var hide = new MaskStroke(layer.Mask, null, hides: true, 0.5);
        hide.LineTo(50, 40, 30, 1);
        hide.LineTo(200, 40, 30, 1);
        Assert.InRange(Alpha(layer, 100, 40), 127, 128);
        var step = hide.Finish(document, layer, "a")!;
        var back = new MaskStroke(layer.Mask, null, hides: false, 1);
        back.LineTo(100, 40, 30, 1);
        Assert.Equal(255, Alpha(layer, 100, 40));
        back.Finish(document, layer, "a")!.Undo();
        step.Undo();
        Assert.All(layer.Mask.Coverage, c => Assert.Equal(255, c));
        Assert.Null(new MaskStroke(layer.Mask, null, true, 1).Finish(document, layer, "a"));
    }

    [Fact]
    public void Rotating_and_resizing_take_the_mask_along()
    {
        var layer = HalfHidden().Layers[0];
        var turned = LayerPieces.Transform(layer, b => RasterTransforms.Rotate(b, RotateAngle.Clockwise90), new SKMatrix(0, -1, Height, 1, 0, 0, 0, 0, 1));
        Assert.Equal((0, 255), (Alpha(turned, 40, 140), Alpha(turned, 40, 160)));
        var small = LayerPieces.Resize(layer, Width / 2, Height / 2, ResampleMethod.Bilinear, default);
        Assert.Equal((0, 255), (Alpha(small, 60, 20), Alpha(small, 90, 20)));
        var cropped = LayerPieces.Crop(layer, new PixelRect(100, 10, 100, 50));
        Assert.Equal((0, 255), (Alpha(cropped, 40, 20), Alpha(cropped, 60, 20)));
    }

    /// <summary>Taking the layer out of the canvas and back never shows what was hidden.</summary>
    [Fact]
    public void Moving_takes_the_mask_along_also_outside_the_canvas()
    {
        var layer = HalfHidden().Layers[0];
        var mover = new LayerMover();
        var away = mover.Move(layer.Pixels, layer.Outside, null, -100, 0, layer.Mask);
        var moved = layer.WithPixels(away.Pixels, away.Outside, away.Mask);
        Assert.Equal((0, 255, 0), (Alpha(moved, 40, 40), Alpha(moved, 60, 40), Alpha(moved, 250, 40)));

        var back = new LayerMover().Move(moved.Pixels, moved.Outside, null, 100, 0, moved.Mask);
        var returned = layer.WithPixels(back.Pixels, back.Outside, back.Mask);
        Assert.Equal((0, 0, 255), (Alpha(returned, 5, 40), Alpha(returned, 140, 40), Alpha(returned, 290, 40)));
        returned.IsMaskOn = false;
        Assert.Equal(255, Alpha(returned, 5, 40));
    }

    [Fact]
    public void Merging_and_erasing_what_is_hidden_leave_it_out_for_good()
    {
        var upper = HalfHidden().Layers[0];
        var lower = new RasterLayer("l", new PixelBuffer(Width, Height));
        var merged = Compositor.MergeDown(upper, lower);
        Assert.Null(merged.Mask);
        Assert.Equal((0, 255), (Alpha(merged, 140, 40), Alpha(merged, 160, 40)));
        // What the upper one hides outside the canvas does not hide the lower one there.
        upper.Outside = [new LayerPiece(new PixelBuffer(10, Height), -10, 0, LayerMask.Filled(10, Height, 0))];
        var full = new PixelBuffer(10, Height);
        full.Fill(10, 20, 30, 255);
        lower.Outside = [new LayerPiece(full, -10, 0)];
        Assert.Equal(full.Pixels, Compositor.MergeDown(upper, lower).Outside.Single().Pixels.Pixels);

        var baked = LayerPieces.Bake(upper, [.. LayerPieces.Plain(upper)], Width, Height);
        Assert.Null(baked.Mask);
        Assert.Equal((0, 255), (Alpha(baked, 140, 40), Alpha(baked, 160, 40)));
    }
}
