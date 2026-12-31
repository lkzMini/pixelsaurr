using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public sealed class BrushKindTests
{
    private static (PixelBuffer Pixels, PixelEditRecorder Recorder) Canvas()
    {
        var document = new RasterDocument("t", 200, 80);
        var pixels = new PixelBuffer(200, 80);
        return (pixels, new PixelEditRecorder(document, new RasterLayer("l", pixels)));
    }

    private static byte[] Line(BrushKind kind, double pressure = 1)
    {
        var (pixels, recorder) = Canvas();
        using var stroke = new PaintStroke(recorder, null, SKColors.Black, 1, erase: false, kind);
        stroke.LineTo(30, 40, 30, 1, pressure);
        stroke.LineTo(170, 40, 30, 1, pressure);
        return pixels.Pixels;
    }

    private static long Ink(byte[] pixels) => pixels.Where((_, i) => i % 4 == 3).Sum(a => (long)a);

    [Fact]
    public void Every_brush_paints_its_own_stroke_and_the_same_one_each_time()
    {
        var kinds = Enum.GetValues<BrushKind>().Where(k => k is not (BrushKind.Smudge or BrushKind.HardRound or BrushKind.SoftRound)).ToList();
        var strokes = kinds.Select(k => Line(k)).ToList();

        Assert.All(strokes, s => Assert.True(Ink(s) > 1000));
        Assert.All(kinds.Zip(strokes), p => Assert.Equal(p.Second, Line(p.First)));
        Assert.Equal(strokes.Count, strokes.Select(Convert.ToBase64String).Distinct().Count());
    }

    [Fact]
    public void Pressing_less_paints_less()
    {
        Assert.All(Enum.GetValues<BrushKind>().Where(k => k != BrushKind.Smudge), k => Assert.True(Ink(Line(k, 0.3)) < Ink(Line(k)), k.ToString()));
    }

    [Fact]
    public void Smudging_drags_paint_and_is_undone()
    {
        var (pixels, recorder) = Canvas();
        using (var dot = new PaintStroke(recorder, null, SKColors.Red, 1, erase: false))
        {
            dot.Dab(50, 40, 30, 1);
        }

        var smudge = new SmudgeStroke(recorder, null, 0.9);
        smudge.LineTo(50, 40, 30, 0.4);
        smudge.LineTo(120, 40, 30, 0.4);

        var dragged = (40 * pixels.Stride) + (80 * 4) + 3;
        Assert.InRange(pixels.Pixels[dragged], 20, 255);

        recorder.Finish("x")!.Undo();
        Assert.All(pixels.Pixels, b => Assert.Equal(0, b));
    }

    [Fact]
    public void A_sample_of_every_brush_shows_something()
    {
        Assert.All(Enum.GetValues<BrushKind>(), k => Assert.Contains(BrushSamples.Render(k, 160, 40).Pixels, b => b < 200));
    }
}
