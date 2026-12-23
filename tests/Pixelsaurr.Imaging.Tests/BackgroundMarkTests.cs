using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public class BackgroundMarkTests
{
    private static readonly SKColor Wood = new(222, 184, 145);

    /// <summary>A grey wall over a wooden table with grain, and on them a green thing and a pear nearly of the colour of the wood.</summary>
    private static PixelBuffer StillLife(int scale)
    {
        var pixels = new PixelBuffer(300 * scale, 200 * scale);
        using (var pinned = new PinnedPixels(pixels))
        using (var surface = pinned.CreateSurface())
        using (var paint = new SKPaint { IsAntialias = true })
        {
            surface.Canvas.Scale(scale);
            surface.Canvas.Clear(new SKColor(150, 150, 152));
            paint.Color = Wood;
            surface.Canvas.DrawRect(0, 100, 300, 100, paint);
            paint.Color = new SKColor(110, 170, 80);
            surface.Canvas.DrawOval(110, 80, 25, 50, paint);
            paint.Color = new SKColor(205, 160, 112);
            surface.Canvas.DrawCircle(180, 130, 32, paint);
            paint.Color = new SKColor(238, 206, 160);
            surface.Canvas.DrawCircle(180, 130, 30, paint);
            surface.Flush();
        }

        var random = new Random(4);
        for (var i = 0; i < pixels.Pixels.Length; i += 4)
        {
            var grain = random.Next(-4, 5);
            for (var channel = 0; channel < 3; channel++)
            {
                pixels.Pixels[i + channel] = (byte)Math.Clamp(pixels.Pixels[i + channel] + grain, 0, 255);
            }
        }

        return pixels;
    }

    private static RasterSelection? Mark(BackgroundMap map, int tolerance, BackgroundCorrections? corrections = null, int step = 1) =>
        BackgroundMark.Build(map.Width, map.Height, map, null, corrections, new BackgroundMarkSettings(BackgroundMethod.Color, tolerance, true, 0, 0), step);

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void The_tolerance_that_is_suggested_leaves_things_whole(int scale)
    {
        var map = BackgroundMap.Of(StillLife(scale))!;
        var marked = Mark(map, map.SuggestedTolerance)!;
        foreach (var (x, y) in new[] { (5, 5), (290, 50), (150, 20), (5, 190), (290, 110), (150, 190) })
        {
            Assert.Equal(255, marked.At(x * scale, y * scale));
        }

        foreach (var (x, y) in new[] { (110, 40), (110, 110), (180, 130), (160, 120), (200, 145) })
        {
            Assert.True(marked.At(x * scale, y * scale) == 0, $"({x}, {y}) with {map.SuggestedTolerance}");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void A_click_does_not_go_into_something_of_nearly_the_same_color(int scale)
    {
        var pixels = StillLife(scale);
        var wood = BackgroundMap.Around(pixels, 20 * scale, 180 * scale, 28)!;
        Assert.Equal((255, 255, 0, 0), (wood.At(290 * scale, 190 * scale), wood.At(140 * scale, 185 * scale), wood.At(180 * scale, 130 * scale), wood.At(20 * scale, 50 * scale)));
        Assert.Null(BackgroundMap.Around(pixels, -1, 5, 28));
    }

    [Fact]
    public void A_higher_tolerance_never_marks_less()
    {
        var map = BackgroundMap.Of(StillLife(1))!;
        var last = 0;
        for (var tolerance = 4; tolerance <= 100; tolerance += 8)
        {
            var count = Mark(map, tolerance)?.Mask.Count(m => m == 255) ?? 0;
            Assert.True(count >= last, $"{tolerance}: {count} < {last}");
            last = count;
        }
    }

    [Fact]
    public void A_quick_mark_looks_like_the_exact_one()
    {
        var map = BackgroundMap.Of(StillLife(8))!;
        var step = BackgroundMark.PreviewStep(map.Width, map.Height);
        Assert.True(step > 1);
        var exact = Mark(map, map.SuggestedTolerance)!;
        var quick = Mark(map, map.SuggestedTolerance, step: step)!;
        var different = Enumerable.Range(0, quick.Mask.Length)
            .Count(i => Math.Abs(quick.Mask[i] - exact.At((i % quick.Width * step) + (step / 2), (i / quick.Width * step) + (step / 2))) > 128);
        Assert.InRange(different, 0, quick.Mask.Length / 100);
    }

    [Fact]
    public void Corrections_stay_over_any_tolerance_in_the_order_they_were_made()
    {
        var map = BackgroundMap.Of(StillLife(1))!;
        RasterSelection Box(int x0, int y0, int x1, int y1)
        {
            using var path = Selections.Rectangle(x0, y0, x1, y1);
            return Selections.FromPath(path, 300, 200)!;
        }

        var corrections = BackgroundCorrections.With(null, Box(0, 0, 50, 50), SelectionMode.Subtract);
        corrections = BackgroundCorrections.With(corrections, Box(20, 20, 40, 40), SelectionMode.Add);
        corrections = BackgroundCorrections.With(corrections, Box(170, 120, 190, 140), SelectionMode.Add);
        foreach (var tolerance in new[] { 8, 20, 90 })
        {
            var marked = Mark(map, tolerance, corrections)!;
            Assert.Equal((0, 255, 255, 255), (marked.At(10, 10), marked.At(30, 30), marked.At(180, 130), marked.At(250, 10)));
        }

        var only = BackgroundCorrections.With(corrections, Box(0, 0, 100, 200), SelectionMode.Intersect);
        Assert.Equal((255, 0), (Mark(map, 20, only)!.At(30, 30), Mark(map, 20, only)!.At(180, 130)));
    }

    [Fact]
    public void Without_a_map_there_are_only_corrections()
    {
        Assert.Null(BackgroundMark.Build(10, 10, null, null, null, new BackgroundMarkSettings(BackgroundMethod.Color, 20, true, 1, 0)));
        var all = Selections.All(10, 10);
        Assert.Equal(255, BackgroundMark.Build(10, 10, null, null, BackgroundCorrections.With(null, all, SelectionMode.Add), new BackgroundMarkSettings(BackgroundMethod.Color, 20, true, 0, 0))!.At(5, 5));
    }
}
