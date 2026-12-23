using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.Imaging.Tests;

/// <summary>Moving, scaling and turning layers without losing what they were.</summary>
public class LayerTransformTests
{
    private const int Width = 300;
    private const int Height = 200;
    private static readonly Point2 Middle = new(150, 100);

    /// <summary>A layer with noise, the hardest to make small and large again, in the middle or all over.</summary>
    private static RasterLayer Noise(bool isFull)
    {
        var rect = isFull ? new PixelRect(0, 0, Width, Height) : new PixelRect(100, 60, 80, 70);
        var pixels = PixelBuffer.Empty(Width, Height);
        var data = new byte[rect.Area * 4];
        new Random(1).NextBytes(data);
        for (var i = 3; i < data.Length; i += 4)
        {
            data[i] = 255;
        }

        PixelCopy.Write(pixels, rect, data);
        pixels.MarkPainted(rect);
        return new RasterLayer("Noise", pixels);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Small_and_large_again_is_the_same(bool isFull)
    {
        var layer = Noise(isFull);
        var small = LayerTransform.Apply(layer, Matrix2D.Scale(0.13, 0.13, Middle));
        Assert.NotEqual(layer.Pixels.Pixels, small.Pixels.Pixels);

        var turned = LayerTransform.Apply(small, Matrix2D.Rotation(33, Middle));
        var back = LayerTransform.Apply(LayerTransform.Apply(turned, Matrix2D.Rotation(-33, Middle)), Matrix2D.Scale(1 / 0.13, 1 / 0.13, Middle));

        Assert.Equal(layer.Pixels.Pixels, back.Pixels.Pixels);
        Assert.Empty(back.Outside);
        Assert.Equal(layer.Id, back.Id);
    }

    [Fact]
    public void Painting_on_it_starts_from_what_is_seen_and_undoing_that_from_the_original()
    {
        var document = RasterDocument.CreateBlank("Test", Width, Height, "Photo", (0, 0, 0, 255));
        var small = LayerTransform.Apply(Noise(true), Matrix2D.Scale(0.5, 0.5, Middle));
        document.Add(small);
        Assert.NotNull(small.Source);

        var recorder = new PixelEditRecorder(document, small);
        recorder.Touch(new PixelRect(120, 90, 4, 4));
        PixelCopy.Write(small.Pixels, new PixelRect(120, 90, 4, 4), new byte[64]);
        document.NotifyPixelsChanged(small, new PixelRect(120, 90, 4, 4));
        document.History.Record(recorder.Finish("Doc_Paint")!);
        Assert.Null(small.Source);

        document.History.Undo();
        Assert.NotNull(small.Source);
    }

    [Fact]
    public void What_goes_beyond_the_canvas_comes_back()
    {
        var layer = Noise(true);
        var large = LayerTransform.Apply(layer, Matrix2D.Scale(3, 3, Middle));
        Assert.Equal(4, large.Outside.Count);
        Assert.Equal(255, large.Pixels.Pixels[3]);

        var moved = LayerTransform.Apply(large, Matrix2D.Translation(1000, 0));
        Assert.Equal(PixelRect.Empty, LayerTransform.Shown(moved.Pixels));

        var back = LayerTransform.Apply(moved, Matrix2D.Translation(-1000, 0) * Matrix2D.Scale(1 / 3.0, 1 / 3.0, Middle));
        Assert.Equal(layer.Pixels.Pixels, back.Pixels.Pixels);
    }

    [Fact]
    public void Quarter_turns_and_mirrors_are_exact()
    {
        var layer = Noise(false);
        var turned = LayerTransform.Apply(layer, Matrix2D.Rotation(90, new Point2(140, 95)));
        var right = RasterTransforms.Rotate(PixelBuffer.CopyOf(80, 70, PixelCopy.Read(layer.Pixels, new PixelRect(100, 60, 80, 70))), RotateAngle.Clockwise90);
        Assert.Equal(new PixelRect(105, 55, 70, 80), LayerTransform.Shown(turned.Pixels));
        Assert.Equal(right.Pixels, PixelCopy.Read(turned.Pixels, new PixelRect(105, 55, 70, 80)));

        var mirrored = LayerTransform.Apply(layer, Matrix2D.Scale(-1, 1, new Point2(140, 95)));
        Assert.Equal(PixelCopy.Read(layer.Pixels, new PixelRect(100, 60, 1, 70)), PixelCopy.Read(mirrored.Pixels, new PixelRect(179, 60, 1, 70)));
    }

    [Fact]
    public void What_is_hidden_goes_along_and_comes_back()
    {
        var layer = Noise(true);
        layer.Mask = LayerMask.Keeping(null, Width, Height, new PixelRect(50, 40, 100, 100), 255);
        var small = LayerTransform.Apply(layer, Matrix2D.Scale(0.5, 0.5, new Point2(0, 0)));
        Assert.Equal(new Rect2(25, 20, 50, 50), LayerTransform.BoxOf(small)!.Value.Bounds);

        var back = LayerTransform.Apply(small, Matrix2D.Scale(2, 2, new Point2(0, 0)));
        Assert.Equal(layer.Mask.Coverage, back.Mask!.Coverage);
        Assert.Equal(layer.Pixels.Pixels, back.Pixels.Pixels);
    }

    [Fact]
    public void The_mask_of_a_folder_goes_along_and_keeps_what_it_says_around()
    {
        var folder = new RasterFolder("Folder") { Mask = LayerMask.Keeping(null, Width, Height, new PixelRect(50, 40, 100, 100), 0) };
        var small = LayerTransform.Apply(folder, Matrix2D.Scale(0.5, 0.5, new Point2(0, 0)));
        Assert.Equal(0, small.Mask!.Coverage[(190 * Width) + 290]);
        Assert.Equal(255, small.Mask.Coverage[(30 * Width) + 40]);
        Assert.Equal(folder.Mask.Coverage, LayerTransform.Apply(small, Matrix2D.Scale(2, 2, new Point2(0, 0))).Mask!.Coverage);
    }

    [Fact]
    public void Making_a_photo_small_averages_it_and_keeps_its_edges_solid()
    {
        var pixels = new PixelBuffer(Width, Height);
        for (var i = 0; i < pixels.Pixels.Length; i += 4)
        {
            pixels.Pixels.AsSpan(i, 3).Fill((byte)((((i / 4) + (i / 4 / Width)) % 2) * 255));
            pixels.Pixels[i + 3] = 255;
        }

        var small = LayerTransform.Apply(new RasterLayer("Checks", pixels), Matrix2D.Scale(0.1, 0.1));
        for (var y = 0; y < 20; y++)
        {
            for (var x = 0; x < 30; x++)
            {
                var at = ((y * Width) + x) * 4;
                Assert.InRange(small.Pixels.Pixels[at], 120, 135);
                Assert.Equal(255, small.Pixels.Pixels[at + 3]);
            }
        }

        Assert.Equal(new PixelRect(0, 0, 30, 20), LayerTransform.Shown(small.Pixels));
    }
}
