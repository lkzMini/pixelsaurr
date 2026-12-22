using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public class StraighteningTests
{
    [Theory]
    [InlineData(0, 0, 100, 5, -2.86)]
    [InlineData(100, 5, 0, 0, -2.86)]
    [InlineData(0, 0, 5, 100, 2.86)]
    [InlineData(0, 0, 100, 0, 0)]
    [InlineData(7, 7, 7, 7, 0)]
    public void The_angle_makes_the_line_level_or_upright(double x0, double y0, double x1, double y1, double expected) =>
        Assert.Equal(expected, Straightening.AngleOf(x0, y0, x1, y1), 2);

    [Fact]
    public void A_crooked_line_ends_up_level_and_the_corners_are_full()
    {
        var layer = new RasterLayer("l", new PixelBuffer(400, 300));
        layer.Pixels.Fill(255, 255, 255, 255);
        using (var pinned = new PinnedPixels(layer.Pixels))
        using (var surface = pinned.CreateSurface())
        using (var paint = new SKPaint { Color = SKColors.Black, StrokeWidth = 4 })
        {
            surface.Canvas.DrawLine(0, 130, 400, 170, paint);
            surface.Flush();
        }

        layer.Mask = LayerMask.Filled(400, 300, 200);
        var level = Straightening.Apply(layer, Straightening.AngleOf(0, 130, 400, 170));
        var (width, height) = (level.Pixels.Width, level.Pixels.Height);
        int DarkestRow(int x) => Enumerable.Range(0, height).MinBy(y => level.Pixels.Pixels[(((y * width) + x) * 4) + 1]);
        Assert.InRange(DarkestRow(10) - DarkestRow(width - 10), -1, 1);
        Assert.All(new[] { 0, width - 1, (height - 1) * width, (width * height) - 1 }, i => Assert.Equal(255, level.Pixels.Pixels[(i * 4) + 3]));
        Assert.All(level.Mask!.Coverage, c => Assert.InRange(c, (byte)199, (byte)201));
    }

    [Fact]
    public void Without_turning_nothing_is_lost()
    {
        Assert.Equal(SKRect.Create(0, 0, 400, 300), Straightening.Frame(400, 300, 0));
        var layer = new RasterLayer("l", new PixelBuffer(40, 30));
        new Random(1).NextBytes(layer.Pixels.Pixels);
        for (var i = 3; i < layer.Pixels.Pixels.Length; i += 4)
        {
            layer.Pixels.Pixels[i] = 255;
        }

        Assert.Equal(layer.Pixels.Pixels, Straightening.Apply(layer, 0).Pixels.Pixels);
    }
}
