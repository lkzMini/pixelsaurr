using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public class ColorSelectionTests
{
    /// <summary>White, with a black square in the middle and another one apart.</summary>
    private static PixelBuffer Squares()
    {
        var buffer = new PixelBuffer(100, 60);
        buffer.Fill(255, 255, 255, 255);
        using var pinned = new PinnedPixels(buffer);
        using var surface = pinned.CreateSurface();
        using var paint = new SKPaint { Color = SKColors.Black };
        surface.Canvas.DrawRect(20, 20, 20, 20, paint);
        surface.Canvas.DrawRect(60, 20, 20, 20, paint);
        surface.Flush();
        return buffer;
    }

    private static RasterSelection? Background(PixelBuffer pixels)
    {
        var map = BackgroundMap.Of(pixels)!;
        return BackgroundMark.Build(pixels.Width, pixels.Height, map, null, null, new BackgroundMarkSettings(BackgroundMethod.Color, map.SuggestedTolerance, true, 0, 0));
    }

    [Fact]
    public void Wand_takes_the_connected_area_or_that_colour_everywhere()
    {
        var pixels = Squares();
        var one = ColorSelection.Similar(pixels, 30, 30, 10, contiguous: true)!;
        Assert.Equal(255, one.At(20, 20));
        Assert.Equal(0, one.At(70, 30));
        Assert.Equal(0, one.At(15, 30));
        Assert.Equal(255, ColorSelection.Similar(pixels, 30, 30, 10, contiguous: false)!.At(70, 30));
        Assert.Null(ColorSelection.Similar(pixels, 100, 30, 10, contiguous: true));
    }

    [Fact]
    public void Wand_ignores_the_pinholes_of_the_grain_and_smooths_the_edge()
    {
        var pixels = Squares();
        pixels.Pixels[((10 * 100) + 10) * 4] = 0;
        var background = ColorSelection.Similar(pixels, 0, 0, 10, contiguous: true)!;
        Assert.Equal(255, background.At(10, 10));
        Assert.InRange((int)background.At(20, 30), 1, 254);
        Assert.Equal(0, background.At(22, 30));
    }

    /// <summary>A wall that gets darker, with grain, and someone in dark clothes who reaches the bottom edge.</summary>
    [Fact]
    public void The_background_is_told_apart_from_who_stands_in_front()
    {
        var pixels = new PixelBuffer(200, 150);
        var random = new Random(3);
        for (var y = 0; y < 150; y++)
        {
            for (var x = 0; x < 200; x++)
            {
                var isPerson = Math.Pow((x - 100) / 40.0, 2) + Math.Pow((y - 110) / 70.0, 2) < 1;
                var wall = 215 - (x / 5) + random.Next(-6, 7);
                var i = ((y * 200) + x) * 4;
                pixels.Pixels[i] = (byte)(isPerson ? 60 : wall);
                pixels.Pixels[i + 1] = (byte)(isPerson ? 40 : wall);
                pixels.Pixels[i + 2] = (byte)(isPerson ? 90 : wall - 10);
                pixels.Pixels[i + 3] = 255;
            }
        }

        var background = Background(pixels)!;
        Assert.Equal((255, 255, 255), (background.At(0, 0), background.At(199, 0), background.At(5, 149)));
        Assert.Equal((0, 0, 0), (background.At(100, 60), background.At(100, 149), background.At(130, 110)));
        Assert.InRange(background.Mask.Count(m => m == 255), 20_000, 23_500);
    }

    /// <summary>A sky from blue to orange, over the land, is one background without bands left in the middle.</summary>
    [Fact]
    public void A_sky_that_changes_colour_is_taken_whole()
    {
        var pixels = new PixelBuffer(200, 300);
        using (var pinned = new PinnedPixels(pixels))
        using (var surface = pinned.CreateSurface())
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 200), [new SKColor(40, 64, 111), new SKColor(229, 138, 107)], SKShaderTileMode.Clamp))
        using (var sky = new SKPaint { Shader = shader })
        using (var land = new SKPaint { Color = new SKColor(30, 50, 20) })
        using (var sun = new SKPaint { Color = new SKColor(255, 250, 220) })
        {
            surface.Canvas.DrawRect(0, 0, 200, 300, land);
            surface.Canvas.DrawRect(0, 0, 200, 200, sky);
            surface.Canvas.DrawCircle(100, 150, 30, sun);
            surface.Flush();
        }

        var background = Background(pixels)!;
        Assert.All(Enumerable.Range(0, 198), y => Assert.Equal(255, background.At(20, y)));
        Assert.Equal((0, 0), (background.At(100, 150), background.At(20, 250)));
    }

    [Fact]
    public void Without_a_common_colour_at_the_edges_there_is_no_guess()
    {
        var pixels = new PixelBuffer(120, 90);
        new Random(5).NextBytes(pixels.Pixels);
        Assert.Null(BackgroundMap.Of(pixels));
    }

    [Fact]
    public void What_the_wand_chose_combines_with_shapes_and_inverts()
    {
        var one = ColorSelection.Similar(Squares(), 30, 30, 10, contiguous: true)!;
        using var other = Selections.Rectangle(60, 20, 80, 40);
        var both = Selections.Combine(one, other, SelectionMode.Add, 100, 60)!;
        Assert.Equal((255, 255, 0), (both.At(30, 30), both.At(70, 30), both.At(50, 30)));
        using var half = Selections.Rectangle(0, 0, 30, 60);
        var less = Selections.Combine(both, half, SelectionMode.Subtract, 100, 60)!;
        Assert.Equal((0, 255, 255), (less.At(25, 30), less.At(35, 30), less.At(70, 30)));
        Assert.Equal(0, Selections.Combine(both, half, SelectionMode.Intersect, 100, 60)!.At(35, 30));
        var rest = Selections.Invert(both, 100, 60)!;
        Assert.Equal((0, 255), (rest.At(30, 30), rest.At(50, 30)));
        Assert.Equal((0, 255), (Selections.Translate(both, 25, 0, 100, 60)!.At(30, 30), Selections.Translate(both, 25, 0, 100, 60)!.At(50, 30)));
    }

    [Fact]
    public void A_soft_edge_fades_both_ways_and_never_adds_up()
    {
        using var shape = Selections.Rectangle(0, 0, 50, 60);
        var soft = Selections.Combine(null, shape, SelectionMode.Replace, 100, 60, softness: 12)!;
        Assert.InRange((int)soft.At(49, 30), 100, 155);
        Assert.InRange((int)soft.At(45, 30), 156, 254);
        Assert.InRange((int)soft.At(54, 30), 1, 99);
        Assert.Equal((255, 0), (soft.At(30, 30), soft.At(70, 30)));
        Assert.Equal(255, soft.At(0, 0));
        Assert.Equal(soft.Mask, Selections.Soften(Selections.Soften(soft, 30), 12)!.Mask);
        Assert.Same(soft.Sharp, Selections.Soften(soft, 0));
        Assert.Equal(12, Selections.Invert(soft, 100, 60)!.Softness);
    }

    [Fact]
    public void The_edge_moves_out_and_in()
    {
        using var shape = Selections.Rectangle(40, 20, 60, 40);
        var selection = Selections.FromPath(shape, 100, 60)!;
        Assert.Equal(new PixelRect(37, 17, 26, 26), Selections.Grow(selection, 3)!.Bounds);
        Assert.Equal(new PixelRect(43, 23, 14, 14), Selections.Grow(selection, -3)!.Bounds);
        Assert.Null(Selections.Grow(selection, -20));
    }

    /// <summary>Tracing the mask and filling the outline gives the mask back, with holes and corners that touch.</summary>
    [Fact]
    public void The_outline_goes_around_every_piece_and_hole()
    {
        const int Size = 40;
        var mask = new byte[Size * Size];
        var random = new Random(7);
        for (var i = 0; i < mask.Length; i++)
        {
            mask[i] = random.Next(3) == 0 ? (byte)0 : (byte)255;
        }

        using var outline = Selections.ToPath(Selections.FromMask(mask, Size, Size));
        Assert.Equal(mask, Selections.FromPath(outline, Size, Size)!.Mask);
    }

    [Fact]
    public void Trying_softnesses_is_one_undo_step()
    {
        var document = RasterDocument.CreateBlank("t", 100, 60, "b", null);
        using var shape = Selections.Rectangle(0, 0, 50, 60);
        var sharp = Selections.FromPath(shape, 100, 60)!;
        document.History.Execute(new SetSelectionCommand(document, sharp, "a"));
        document.History.Execute(new SetSelectionCommand(document, Selections.Soften(sharp, 4), "a"));
        document.History.Execute(new SetSelectionCommand(document, Selections.Soften(sharp, 9), "a"));
        Assert.Equal(9, document.Selection!.Softness);
        document.History.Undo();
        Assert.Null(document.Selection);
    }
}
