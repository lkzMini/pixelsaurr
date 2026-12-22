using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging.Tests;

public class TransformTests
{
    /// <summary>3 × 2 image whose blue channel holds the pixel index (0–5).</summary>
    private static PixelBuffer Indexed()
    {
        var b = new PixelBuffer(3, 2);
        for (var i = 0; i < 6; i++)
        {
            b.Pixels[i * 4] = (byte)i;
            b.Pixels[(i * 4) + 3] = 255;
        }

        return b;
    }

    private static int[] Indices(PixelBuffer b) => [.. Enumerable.Range(0, b.Width * b.Height).Select(i => (int)b.Pixels[i * 4])];

    // Source rows: [0 1 2] / [3 4 5]
    [Fact]
    public void Rotate_clockwise() => Assert.Equal([3, 0, 4, 1, 5, 2], Indices(RasterTransforms.Rotate(Indexed(), RotateAngle.Clockwise90)));

    [Fact]
    public void Rotate_counter_clockwise() => Assert.Equal([2, 5, 1, 4, 0, 3], Indices(RasterTransforms.Rotate(Indexed(), RotateAngle.CounterClockwise90)));

    [Fact]
    public void Rotate_half() => Assert.Equal([5, 4, 3, 2, 1, 0], Indices(RasterTransforms.Rotate(Indexed(), RotateAngle.Half)));

    [Fact]
    public void Flip_horizontal() => Assert.Equal([2, 1, 0, 5, 4, 3], Indices(RasterTransforms.FlipHorizontal(Indexed())));

    [Fact]
    public void Flip_vertical() => Assert.Equal([3, 4, 5, 0, 1, 2], Indices(RasterTransforms.FlipVertical(Indexed())));

    [Fact]
    public void Rotated_dimensions_swap()
    {
        var rotated = RasterTransforms.Rotate(Indexed(), RotateAngle.Clockwise90);
        Assert.Equal((2, 3), (rotated.Width, rotated.Height));
    }

    [Fact]
    public void Reframe_grows_with_fill_and_crops_with_negative_offset()
    {
        var grown = RasterTransforms.Reframe(Indexed(), 5, 4, 1, 1, 0xFFFFFFFF);
        Assert.Equal((5, 4), (grown.Width, grown.Height));
        Assert.Equal(255, grown.Pixels[0]);
        Assert.Equal(0, grown.Pixels[((1 * 5) + 1) * 4]);
        Assert.Equal(5, grown.Pixels[((2 * 5) + 3) * 4]);

        var cropped = RasterTransforms.Reframe(Indexed(), 2, 1, -1, -1);
        Assert.Equal([4, 5], Indices(cropped));
    }

    [Theory]
    [InlineData(ResampleMethod.Nearest)]
    [InlineData(ResampleMethod.Bilinear)]
    [InlineData(ResampleMethod.Bicubic)]
    [InlineData(ResampleMethod.Lanczos)]
    public void Resize_keeps_a_flat_color_and_premultiplied_alpha(ResampleMethod method)
    {
        var source = new PixelBuffer(64, 48);
        source.Fill(40, 120, 200, 128);

        var result = RasterTransforms.Resize(source, 20, 15, method);

        Assert.Equal((20, 15), (result.Width, result.Height));
        var p = result.Pixels.AsSpan(((7 * 20) + 10) * 4, 4).ToArray();
        Assert.InRange(p[3], 127, 129);
        Assert.InRange(p[2], 99, 102);
        Assert.InRange(p[0], 19, 21);
    }

    [Fact]
    public void Resize_can_be_cancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => RasterTransforms.Resize(new PixelBuffer(2000, 2000), 4000, 4000, ResampleMethod.Lanczos, cancel.Token));
    }

    [Fact]
    public async Task Tile_cache_composites_every_tile_and_recomposites_invalidated_ones()
    {
        var layer = new PixelBuffer(600, 300);
        layer.Fill(0, 0, 255, 255);
        using var cache = new CompositeTileCache();
        cache.SetLayers([new LayerState(layer, true, 1, BlendMode.Normal)], 600, 300);
        await cache.WhenIdleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(6, cache.Grid.Count);

        layer.Fill(255, 0, 0, 255);
        cache.Invalidate(new PixelRect(10, 10, 1, 1));
        Assert.Equal(1, cache.PendingTiles);
        await cache.WhenIdleAsync(TestContext.Current.CancellationToken);

        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(600, 300));
        cache.Draw(surface.Canvas, new PixelRect(0, 0, 600, 300), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Nearest));
        using var snapshot = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot);
        Assert.Equal(SkiaSharp.SKColors.Blue, bitmap.GetPixel(10, 10));
        Assert.Equal(SkiaSharp.SKColors.Red, bitmap.GetPixel(400, 10));
    }

    [Fact]
    public async Task SingleOpaqueLayerIsSharedWithTheDisplayInsteadOfCopied()
    {
        var layer = new PixelBuffer(1024, 512);
        layer.Fill(0, 0, 255, 255);
        Assert.True(layer.IsPinned);
        using var cache = new CompositeTileCache();
        cache.SetLayers([new LayerState(layer, true, 1, BlendMode.Multiply)], 1024, 512);
        await cache.WhenIdleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, cache.CachedBytes);

        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1024, 512));
        cache.Draw(surface.Canvas, new PixelRect(0, 0, 1024, 512), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Nearest));
        using (var snapshot = surface.Snapshot())
        using (var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot))
        {
            Assert.Equal(SkiaSharp.SKColors.Red, bitmap.GetPixel(700, 400));
        }

        var second = new PixelBuffer(1024, 512);
        cache.SetLayers([new LayerState(layer, true, 1, BlendMode.Normal), new LayerState(second, true, 1, BlendMode.Normal)], 1024, 512);
        await cache.WhenIdleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1024L * 512 * 4, cache.CachedBytes);

        cache.SetLayers([new LayerState(layer, true, 0.5, BlendMode.Normal)], 1024, 512);
        await cache.WhenIdleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1024L * 512 * 4, cache.CachedBytes);
    }
}
