using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging.Tests;

/// <summary>
/// Expected values were computed by hand with the W3C Compositing and Blending formulas, in premultiplied alpha:
///   Cs' = (1 − αb)·Cs + αb·B(Cb, Cs);  co = αs·Cs' + αb·Cb·(1 − αs);  αo = αs + αb·(1 − αs)
/// with B(Cb, Cs) = Cs (normal), Cb·Cs (multiply), Cb + Cs − Cb·Cs (screen),
/// Cb ≤ ½ ? 2·Cs·Cb : 1 − 2·(1 − Cs)·(1 − Cb) (overlay), min (darken), max (lighten).
/// Backdrop colour (straight) R200 G100 B50, source R100 G150 B250. Results are premultiplied bytes (R, G, B, A).
/// </summary>
public class CompositorTests
{
    public static TheoryData<BlendMode, int, int, int> Opaque => new()
    {
        // αb = αs = 1: co = B(Cb, Cs)
        { BlendMode.Normal, 100, 150, 250 },
        { BlendMode.Multiply, 78, 59, 49 },     // 200·100/255 = 78.43, 100·150/255 = 58.82, 50·250/255 = 49.02
        { BlendMode.Screen, 222, 191, 251 },    // 200 + 100 − 78.43 = 221.57 …
        { BlendMode.Overlay, 188, 118, 98 },    // R: Cb = .784 > ½ → 1 − 2·.608·.216 = .738 → 188.1; G: 2·.588·.392 = .461 → 117.6
        { BlendMode.Darken, 100, 100, 50 },
        { BlendMode.Lighten, 200, 150, 250 },
    };

    public static TheoryData<BlendMode, int, int, int> HalfOpacity => new()
    {
        // αb = 1, layer opacity 0.5 → αs = 128/255: co = αs·B + Cb·(1 − αs)
        { BlendMode.Normal, 150, 125, 150 },    // 100·.502 + 200·.498 = 149.8
        { BlendMode.Multiply, 139, 79, 50 },    // 78.43·.502 + 200·.498 = 138.98
        { BlendMode.Screen, 211, 146, 151 },
        { BlendMode.Overlay, 194, 109, 74 },
        { BlendMode.Darken, 150, 100, 50 },
        { BlendMode.Lighten, 200, 125, 150 },
    };

    public static TheoryData<BlendMode, int, int, int> BothTranslucent => new()
    {
        // αb = .6 (backdrop premultiplied 120, 60, 30, 153), αs = .4 (source premultiplied 40, 60, 100, 102), αo = .76 → 193.8
        { BlendMode.Normal, 112, 96, 118 },     // .4·.392 + .6·.784·.6 = .439 → 112.0
        { BlendMode.Multiply, 107, 74, 70 },    // Cs' = .4·.392 + .6·.3075 = .341; .4·.341 + .282 = .419 → 106.8
        { BlendMode.Screen, 141, 106, 118 },
        { BlendMode.Overlay, 133, 88, 82 },
        { BlendMode.Darken, 112, 84, 70 },
        { BlendMode.Lighten, 136, 96, 118 },
    };

    private static PixelBuffer Pixel(byte r, byte g, byte b, byte a) => new(1, 1, [b, g, r, a]);

    private static (int R, int G, int B, int A) Composite(PixelBuffer backdrop, PixelBuffer source, BlendMode mode, double opacity)
    {
        var result = Compositor.Flatten(
            [new LayerState(backdrop, true, 1, BlendMode.Normal), new LayerState(source, true, opacity, mode)], 1, 1);
        var p = result.Pixels;
        return (p[2], p[1], p[0], p[3]);
    }

    private static void AssertClose((int R, int G, int B, int A) actual, int r, int g, int b, int a)
    {
        Assert.InRange(actual.R, r - 1, r + 1);
        Assert.InRange(actual.G, g - 1, g + 1);
        Assert.InRange(actual.B, b - 1, b + 1);
        Assert.InRange(actual.A, a - 1, a + 1);
    }

    [Theory]
    [MemberData(nameof(Opaque))]
    public void Opaque_layers_match_reference(BlendMode mode, int r, int g, int b) =>
        AssertClose(Composite(Pixel(200, 100, 50, 255), Pixel(100, 150, 250, 255), mode, 1), r, g, b, 255);

    [Theory]
    [MemberData(nameof(HalfOpacity))]
    public void Layer_opacity_scales_the_source(BlendMode mode, int r, int g, int b) =>
        AssertClose(Composite(Pixel(200, 100, 50, 255), Pixel(100, 150, 250, 255), mode, 0.5), r, g, b, 255);

    [Theory]
    [MemberData(nameof(BothTranslucent))]
    public void Premultiplied_translucent_layers_match_reference(BlendMode mode, int r, int g, int b) =>
        AssertClose(Composite(Pixel(120, 60, 30, 153), Pixel(40, 60, 100, 102), mode, 1), r, g, b, 194);

    [Fact]
    public void Hidden_layers_do_not_contribute()
    {
        var result = Compositor.Flatten(
            [new LayerState(Pixel(10, 20, 30, 255), true, 1, BlendMode.Normal), new LayerState(Pixel(200, 200, 200, 255), false, 1, BlendMode.Normal)], 1, 1);

        Assert.Equal(new byte[] { 30, 20, 10, 255 }, result.Pixels);
    }

    [Fact]
    public void Composite_of_a_rect_matches_the_same_area_of_the_full_flatten()
    {
        var bottom = new PixelBuffer(300, 300);
        bottom.Fill(0, 0, 255, 255);
        var top = new PixelBuffer(300, 300);
        for (var i = 0; i < top.Pixels.Length; i += 4)
        {
            top.Pixels[i] = (byte)(i / 4 % 300 * 255 / 299);
            top.Pixels[i + 3] = 255;
        }

        LayerState[] layers = [new(bottom, true, 1, BlendMode.Normal), new(top, true, 0.7, BlendMode.Screen)];
        var full = Compositor.Flatten(layers, 300, 300);
        var rect = new PixelRect(256, 0, 44, 256);
        var tile = new PixelBuffer(rect.Width, rect.Height);
        using (var pinned = new PinnedPixels(tile))
        using (var surface = pinned.CreateSurface())
        {
            Compositor.Composite(layers, rect, surface.Canvas);
        }

        Assert.Equal(PixelCopy.Read(full, rect), tile.Pixels);
    }

    [Fact]
    public void Merge_down_keeps_lower_properties_and_bakes_upper_mode()
    {
        var lower = new RasterLayer("Bottom", Pixel(200, 100, 50, 255)) { Opacity = 0.8, BlendMode = BlendMode.Darken };
        var upper = new RasterLayer("Top", Pixel(100, 150, 250, 255)) { BlendMode = BlendMode.Multiply };

        var merged = Compositor.MergeDown(upper, lower);

        var pixels = merged.Pixels.Pixels;
        AssertClose((pixels[2], pixels[1], pixels[0], pixels[3]), 78, 59, 49, 255);
        Assert.Equal((0.8, BlendMode.Darken), (merged.Opacity, merged.BlendMode));
    }

    [Fact]
    public void Merging_onto_a_faded_layer_does_not_fade_the_upper_one()
    {
        var backdrop = new RasterLayer("Paper", Pixel(255, 255, 255, 255));
        var lower = new RasterLayer("Faded", Pixel(200, 100, 50, 255)) { Opacity = 0.4 };
        var upper = new RasterLayer("Dot", Pixel(100, 150, 250, 180));
        var before = Compositor.Flatten([LayerState.Of(backdrop), LayerState.Of(lower), LayerState.Of(upper)], 1, 1).Pixels;

        var after = Compositor.Flatten([LayerState.Of(backdrop), LayerState.Of(Compositor.MergeDown(upper, lower))], 1, 1).Pixels;

        AssertClose((after[2], after[1], after[0], after[3]), before[2], before[1], before[0], before[3]);
    }
}
