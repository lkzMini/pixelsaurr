using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public class LayerEffectsTests
{
    private const int Width = 700;
    private const int Height = 300;
    private static readonly OutlineEffect Red = new(new RgbaColor(255, 0, 0), 10);
    private static readonly ShadowEffect Black = new(RgbaColor.Black, 1, 30, 20, 0);

    /// <summary>A white square of 100 px at (480, 100), across the edge between two squares of the renderer.</summary>
    private static RasterLayer Square(LayerEffects effects)
    {
        var layer = new RasterLayer("s", new PixelBuffer(Width, Height)) { Effects = effects };
        for (var y = 100; y < 200; y++)
        {
            layer.Pixels.Pixels.AsSpan(((y * Width) + 480) * 4, 400).Fill(255);
        }

        return layer;
    }

    private static (int R, int A) At(PixelBuffer pixels, int x, int y)
    {
        var i = ((y * pixels.Width) + x) * 4;
        return (pixels.Pixels[i + 2], pixels.Pixels[i + 3]);
    }

    private static PixelBuffer Seen(params RasterLayer[] layers) =>
        Compositor.Flatten([.. layers.SelectMany(l => LayerPieces.States(l))], Width, Height);

    [Fact]
    public void The_outline_goes_around_with_round_corners_and_leaves_the_content()
    {
        var seen = Seen(Square(new LayerEffects(null, Red)));
        Assert.Equal((255, 255), At(seen, 471, 150));
        Assert.Equal((0, 0), At(seen, 468, 150));
        Assert.Equal((255, 255), At(seen, 588, 150));
        Assert.Equal((0, 0), At(seen, 472, 92));
        Assert.Equal((255, 255), At(seen, 475, 95));
        Assert.Equal(255, seen.Pixels[(((150 * Width) + 530) * 4) + 1]);
    }

    [Fact]
    public void The_shadow_falls_behind_and_follows_the_outline()
    {
        var seen = Seen(Square(new LayerEffects(Black, null)));
        Assert.Equal((0, 255), At(seen, 605, 215));
        Assert.Equal((255, 255), At(seen, 575, 195));
        Assert.Equal((0, 0), At(seen, 615, 150));
        Assert.Equal((0, 255), At(Seen(Square(new LayerEffects(Black, Red))), 615, 150));

        var soft = Seen(Square(new LayerEffects(Black with { Blur = 20, Opacity = 0.5 }, null)));
        Assert.InRange(At(soft, 609, 170).A, 45, 80);
        Assert.InRange(At(soft, 618, 170).A, 5, 35);
    }

    /// <summary>On screen it is drawn by tiles of another size: they have to match the exported image.</summary>
    [Fact]
    public void The_tiles_of_the_screen_match_the_whole_image()
    {
        var layer = Square(new LayerEffects(Black with { Blur = 24, Opacity = 0.7 }, Red));
        var whole = Seen(layer);
        foreach (var tile in new[] { new PixelRect(256, 0, 256, 256), new PixelRect(512, 0, 188, 256), new PixelRect(512, 256, 188, 44) })
        {
            var part = Compositor.Flatten([LayerState.Of(layer)], tile).Pixels;
            Assert.InRange(part.Zip(PixelCopy.Read(whole, tile), (a, b) => Math.Abs(a - b)).Max(), 0, 2);
        }
    }

    [Fact]
    public void What_is_hidden_has_no_shadow_and_what_is_outside_has()
    {
        var layer = Square(new LayerEffects(Black, null));
        layer.Mask = LayerMask.Filled(Width, Height, 0);
        Assert.All(Seen(layer).Pixels, p => Assert.Equal(0, p));

        layer.Mask = null;
        var piece = new PixelBuffer(20, 20);
        piece.Fill(255, 255, 255, 255);
        layer.Outside = [new LayerPiece(piece, -20, 50)];
        Assert.Equal((0, 255), At(Seen(layer), 25, 75));
        layer.Outside = [];
        Assert.Equal((0, 0), At(Seen(layer), 25, 75));
    }

    [Fact]
    public void Merging_turns_the_effects_into_pixels()
    {
        var lower = new RasterLayer("l", new PixelBuffer(Width, Height));
        var upper = Square(new LayerEffects(Black with { Blur = 8 }, Red));
        upper.Opacity = 0.5;
        var before = Seen(lower, upper);
        var merged = Compositor.MergeDown(upper, lower);
        Assert.Null(merged.Effects);
        Assert.Equal(before.Pixels, Seen(merged).Pixels);

        var onTop = Compositor.MergeDown(new RasterLayer("e", new PixelBuffer(Width, Height)), Square(new LayerEffects(Black, Red)));
        Assert.Null(onTop.Effects);
        Assert.Equal((0, 255), At(Seen(onTop), 605, 215));
    }

    [Fact]
    public void Resizing_the_image_resizes_them_too()
    {
        var small = LayerPieces.Resize(Square(new LayerEffects(Black, Red)), Width / 2, Height / 2, ResampleMethod.Bilinear);
        Assert.Equal(new LayerEffects(Black with { OffsetX = 15, OffsetY = 10 }, Red with { Width = 5 }), small.Effects);
        Assert.Equal(500, new LayerEffects(null, Red).Scale(1000).Outline!.Width);
    }
}
