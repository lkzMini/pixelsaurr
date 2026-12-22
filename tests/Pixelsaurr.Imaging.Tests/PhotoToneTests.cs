using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging.Tests;

public class PhotoToneTests
{
    private const int Width = 200;
    private const int Height = 100;

    private static PixelBuffer Picture(Func<int, int, (double R, double G, double B)> color)
    {
        var pixels = new PixelBuffer(Width, Height);
        for (var i = 0; i < Width * Height; i++)
        {
            var (r, g, b) = color(i % Width, i / Width);
            pixels.Pixels[i * 4] = (byte)b;
            pixels.Pixels[(i * 4) + 1] = (byte)g;
            pixels.Pixels[(i * 4) + 2] = (byte)r;
            pixels.Pixels[(i * 4) + 3] = 255;
        }

        return pixels;
    }

    private static PixelBuffer Adjust(PixelBuffer source, AdjustmentKind kind, params double[] sliders)
    {
        var target = new PixelBuffer(Width, Height);
        Adjustments.Apply(kind, [.. sliders, .. Adjustments.Measure(kind, source)], source, target, new PixelRect(0, 0, Width, Height), null);
        return target;
    }

    private static (int R, int G, int B) At(PixelBuffer pixels, int x, int y)
    {
        var i = ((y * Width) + x) * 4;
        return (pixels.Pixels[i + 2], pixels.Pixels[i + 1], pixels.Pixels[i]);
    }

    [Fact]
    public void Improving_a_dull_dark_yellowish_photo_fixes_the_three_things()
    {
        var photo = Picture((x, _) => (40 + (x * 0.45), 38 + (x * 0.42), 30 + (x * 0.36)));
        var better = Adjust(photo, AdjustmentKind.Improve, 100);
        Assert.True(At(better, 199, 50).G - At(better, 0, 50).G > At(photo, 199, 50).G - At(photo, 0, 50).G + 40);
        Assert.True(At(better, 100, 50).G > At(photo, 100, 50).G + 20);
        var (r, _, b) = At(better, 100, 50);
        Assert.True(r - b < At(photo, 100, 50).R - At(photo, 100, 50).B);
        Assert.Equal(photo.Pixels, Adjust(photo, AdjustmentKind.Improve, 0).Pixels);
    }

    [Fact]
    public void A_good_photo_hardly_changes()
    {
        var photo = Picture((x, _) => (x * 1.28, x * 1.28, x * 1.28));
        var better = Adjust(photo, AdjustmentKind.Improve, 100);
        Assert.InRange(photo.Pixels.Zip(better.Pixels, (a, b) => Math.Abs(a - b)).Max(), 0, 14);
    }

    [Fact]
    public void Vignette_darkens_the_corners_of_the_image_and_not_those_of_the_part_adjusted()
    {
        var grey = Picture((_, _) => (200, 200, 200));
        var whole = Adjust(grey, AdjustmentKind.Vignette, 80, 50);
        Assert.Equal(200, At(whole, 100, 50).R);
        Assert.InRange(At(whole, 0, 0).R, 38, 45);
        Assert.Equal(At(whole, 0, 0), At(whole, 199, 99));

        var rect = new PixelRect(120, 0, 80, 50);
        var part = grey.Clone();
        Adjustments.Apply(AdjustmentKind.Vignette, [80, 50], new PixelBuffer(80, 50, PixelCopy.Read(grey, rect)), part, rect, null);
        Assert.Equal(PixelCopy.Read(whole, rect), PixelCopy.Read(part, rect));
    }

    [Fact]
    public void Warm_and_cold_are_opposite_and_keep_the_brightness()
    {
        var grey = Picture((_, _) => (128, 128, 128));
        var warm = At(Adjust(grey, AdjustmentKind.Temperature, 100, 0), 5, 5);
        var cold = At(Adjust(grey, AdjustmentKind.Temperature, -100, 0), 5, 5);
        Assert.True(warm.R > 140 && warm.B < 100);
        Assert.True(cold.R < 115 && cold.B > 150);
        Assert.InRange((warm.R * 0.2126) + (warm.G * 0.7152) + (warm.B * 0.0722), 126, 130);
        var pink = At(Adjust(grey, AdjustmentKind.Temperature, 0, 100), 5, 5);
        Assert.True(pink.R > pink.G && pink.B > pink.G);
    }

    /// <summary>Half in the dark and half in the light: each slider only reaches its own half, and there is no halo between them.</summary>
    [Fact]
    public void Shadows_and_highlights_only_reach_their_own_area()
    {
        var photo = Picture((x, y) => x < 100 ? (30 + (y % 5), 30 + (y % 5), 30 + (y % 5)) : (225, 225, 225));
        var lifted = Adjust(photo, AdjustmentKind.ShadowsHighlights, 100, 0);
        Assert.True(At(lifted, 20, 50).R > 70);
        Assert.InRange(At(lifted, 180, 50).R, 223, 227);
        Assert.InRange(At(lifted, 98, 50).R - At(lifted, 20, 50).R, -12, 12);
        Assert.True(At(lifted, 20, 54).R > At(lifted, 20, 50).R);

        var lowered = Adjust(photo, AdjustmentKind.ShadowsHighlights, 0, -100);
        Assert.InRange(At(lowered, 20, 50).R, 29, 32);
        Assert.True(At(lowered, 180, 50).R < 200);
        Assert.Equal(photo.Pixels, Adjust(photo, AdjustmentKind.ShadowsHighlights, 0, 0).Pixels);
    }
}
