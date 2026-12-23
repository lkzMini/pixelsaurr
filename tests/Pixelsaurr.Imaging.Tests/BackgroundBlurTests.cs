using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging.Tests;

public class BackgroundBlurTests
{
    private const int Width = 400;
    private const int Height = 260;

    /// <summary>Stripes of two greys behind, and a red block from 150 to 250.</summary>
    private static PixelBuffer Picture(byte alpha = 255)
    {
        var pixels = new PixelBuffer(Width, Height);
        for (var i = 0; i < Width * Height; i++)
        {
            var x = i % Width;
            var gray = (x / 4) % 2 == 0 ? 60 : 140;
            var isBlock = x is >= 150 and < 250;
            var (b, g, r) = isBlock ? (0, 0, 255) : (gray, gray, gray);
            (pixels.Pixels[i * 4], pixels.Pixels[(i * 4) + 1], pixels.Pixels[(i * 4) + 2], pixels.Pixels[(i * 4) + 3]) =
                ((byte)(b * alpha / 255), (byte)(g * alpha / 255), (byte)(r * alpha / 255), alpha);
        }

        return pixels;
    }

    private static RasterSelection Background() =>
        Selections.FromMask([.. Enumerable.Range(0, Width * Height).Select(i => i % Width is >= 150 and < 250 ? (byte)0 : (byte)255)], Width, Height)!;

    private static PixelBuffer Blur(PixelBuffer source, double strength)
    {
        var target = source.Clone();
        Adjustments.Apply(AdjustmentKind.BlurBackground, [strength], source, target, new PixelRect(0, 0, Width, Height), Background(), TestContext.Current.CancellationToken);
        return target;
    }

    private static (int R, int G, int A) At(PixelBuffer pixels, int x, int y) =>
        (pixels.Pixels[(((y * Width) + x) * 4) + 2], pixels.Pixels[(((y * Width) + x) * 4) + 1], pixels.Pixels[(((y * Width) + x) * 4) + 3]);

    [Fact]
    public void The_stripes_go_and_the_subject_leaves_no_halo()
    {
        var blurred = Blur(Picture(), 100);
        Assert.Equal((255, 0, 255), At(blurred, 200, 130));
        foreach (var x in new[] { 20, 100, 148, 149, 250, 300 })
        {
            foreach (var y in new[] { 1, 127, 128, 258 })
            {
                var (r, g, a) = At(blurred, x, y);
                Assert.InRange(r, 85, 115);
                Assert.InRange(r - g, -1, 1);
                Assert.Equal(255, a);
            }
        }
    }

    [Fact]
    public void The_strength_sets_how_much_and_the_transparency_stays()
    {
        var source = Picture(alpha: 128);
        Assert.InRange(At(Blur(source, 0), 21, 50).R - At(source, 21, 50).R, -2, 2);
        var blurred = Blur(source, 100);
        Assert.Equal(128, At(blurred, 21, 50).A);
        Assert.InRange(At(blurred, 21, 50).R, 42, 58);
    }

    [Fact]
    public void Brightening_keeps_black_and_white_and_lifts_the_rest()
    {
        var table = Adjustments.Table(AdjustmentKind.BrightenSubject, [50]);
        Assert.Equal((0, 255), (table[0], table[255]));
        Assert.InRange(table[60], 85, 110);
        Assert.All(Enumerable.Range(1, 255), i => Assert.True(table[i] >= table[i - 1]));
    }
}
