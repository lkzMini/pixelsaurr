using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public class RetouchTests
{
    /// <summary>Something like skin or a wall: grain over a light that changes from side to side.</summary>
    private static RasterDocument Wall(int width = 300, int height = 200)
    {
        var document = RasterDocument.CreateBlank("t", width, height, "b", null);
        var pixels = document.Layers[0].Pixels.Pixels;
        var random = new Random(11);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var (x, y) = (i / 4 % width, i / 4 / width);
            var grain = random.Next(-8, 9);
            pixels[i] = (byte)Math.Clamp(90 + (x / 4) + grain, 0, 255);
            pixels[i + 1] = (byte)Math.Clamp(110 + (x / 4) + (y / 8) + grain, 0, 255);
            pixels[i + 2] = (byte)Math.Clamp(160 + (x / 5) + grain, 0, 255);
            pixels[i + 3] = 255;
        }

        return document;
    }

    private static void Draw(RasterDocument document, Action<SKCanvas, SKPaint> draw)
    {
        using var pinned = new PinnedPixels(document.Layers[0].Pixels);
        using var surface = pinned.CreateSurface();
        using var paint = new SKPaint { Color = new SKColor(40, 20, 20), IsAntialias = true, StrokeWidth = 3 };
        draw(surface.Canvas, paint);
        surface.Flush();
    }

    /// <summary>Average difference with the wall as it was, over an area.</summary>
    private static double Difference(PixelBuffer a, PixelBuffer b, PixelRect area) =>
        PixelCopy.Read(a, area).Zip(PixelCopy.Read(b, area), (x, y) => Math.Abs(x - y)).Average();

    [Fact]
    public void A_painted_over_spot_takes_the_look_of_what_surrounds_it()
    {
        var document = Wall();
        var clean = document.Layers[0].Pixels.Clone();
        Draw(document, (canvas, paint) => canvas.DrawCircle(150, 100, 8, paint));
        var area = new PixelRect(142, 92, 16, 16);
        Assert.True(Difference(document.Layers[0].Pixels, clean, area) > 40);

        var recorder = new PixelEditRecorder(document, document.Layers[0]);
        var changed = SpotHealer.Heal(recorder, [new SKPoint(150, 100)], 24, null);

        // Two different grains of ±8 differ by about 6 on average.
        Assert.InRange(Difference(document.Layers[0].Pixels, clean, area), 0, 7);
        Assert.Equal(0, Difference(document.Layers[0].Pixels, clean, new PixelRect(0, 0, 130, 200)));
        Assert.True(changed.Width < 40);
        recorder.Finish("Heal")!.Undo();
        Assert.True(Difference(document.Layers[0].Pixels, clean, area) > 40);
    }

    [Fact]
    public void A_long_wire_goes_too()
    {
        var document = Wall();
        var clean = document.Layers[0].Pixels.Clone();
        Draw(document, (canvas, paint) => canvas.DrawLine(20, 40, 280, 120, paint));
        SpotHealer.Heal(new PixelEditRecorder(document, document.Layers[0]), [new SKPoint(15, 38.5f), new SKPoint(285, 121.5f)], 9, null);
        Assert.InRange(Difference(document.Layers[0].Pixels, clean, new PixelRect(20, 30, 260, 100)), 0, 2);
    }

    [Fact]
    public void Healing_stays_inside_the_selection_and_the_image()
    {
        var document = Wall(60, 40);
        var clean = document.Layers[0].Pixels.Clone();
        using var shape = Selections.Rectangle(0, 0, 10, 40);
        SpotHealer.Heal(new PixelEditRecorder(document, document.Layers[0]), [new SKPoint(0, 0), new SKPoint(30, 0)], 12, Selections.FromPath(shape, 60, 40));
        Assert.Equal(0, Difference(document.Layers[0].Pixels, clean, new PixelRect(10, 0, 50, 40)));

        // Everything painted over: there is nothing to copy from, so nothing changes.
        document = Wall(20, 20);
        clean = document.Layers[0].Pixels.Clone();
        SpotHealer.Heal(new PixelEditRecorder(document, document.Layers[0]), [new SKPoint(10, 10)], 80, null);
        Assert.Equal(clean.Pixels, document.Layers[0].Pixels.Pixels);
    }

    [Fact]
    public void Clone_copies_what_was_there_before_the_stroke()
    {
        var document = RasterDocument.CreateBlank("t", 600, 100, "b", (255, 255, 255, 255));
        Draw(document, (canvas, paint) => canvas.DrawRect(0, 0, 40, 100, paint));
        var recorder = new PixelEditRecorder(document, document.Layers[0]);
        var stroke = new CloneStroke(recorder, null, -30, 0, 1);
        stroke.LineTo(50, 50, 20, 1);
        stroke.LineTo(300, 50, 20, 1);

        var pixels = document.Layers[0].Pixels.Pixels;
        int Red(int x) => pixels[(((50 * 600) + x) * 4) + 2];
        Assert.Equal((40, 40, 255, 255), (Red(50), Red(69), Red(71), Red(100)));
        recorder.Finish("Clone")!.Undo();
        Assert.Equal(255, Red(50));
    }

    [Fact]
    public void Clone_does_not_paint_what_is_outside_the_image()
    {
        var document = Wall();
        var clean = document.Layers[0].Pixels.Clone();
        var stroke = new CloneStroke(new PixelEditRecorder(document, document.Layers[0]), null, -290, 0, 1);
        stroke.LineTo(280, 100, 30, 1);
        Assert.Equal(PixelRect.Empty, stroke.Touched.Intersect(new PixelRect(0, 0, 290, 200)));
        Assert.Equal(0, Difference(document.Layers[0].Pixels, clean, new PixelRect(0, 0, 290, 200)));
    }
}
