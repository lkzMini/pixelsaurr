using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>A short stroke of a brush, painted by the same code that paints on the picture.</summary>
public static class BrushSamples
{
    public static PixelBuffer Render(BrushKind kind, int width, int height)
    {
        var document = new RasterDocument("sample", width, height);
        var pixels = new PixelBuffer(width, height);
        Array.Fill(pixels.Pixels, (byte)255);
        var layer = new RasterLayer("sample", pixels);
        var recorder = new PixelEditRecorder(document, layer);
        var defaults = BrushDefaults.Of(kind);
        var size = kind switch
        {
            BrushKind.Pencil => 3,
            BrushKind.Ink => height * 0.18,
            BrushKind.Airbrush or BrushKind.Spray => height * 0.75,
            BrushKind.Marker or BrushKind.Smudge => height * 0.45,
            _ => height * 0.42,
        };

        if (kind == BrushKind.Smudge)
        {
            // Something to drag: two dots of paint.
            foreach (var (color, at) in new[] { (new SKColor(230, 90, 40), 0.22), (new SKColor(40, 90, 200), 0.52) })
            {
                using var dot = new PaintStroke(recorder, null, color, 1, erase: false);
                dot.Dab(width * at, height / 2.0, height * 0.6, 0.8);
            }
        }

        BrushStroke stroke = kind == BrushKind.Smudge
            ? new SmudgeStroke(recorder, null, defaults.Opacity / 100)
            : new PaintStroke(recorder, null, new SKColor(30, 34, 40), defaults.Opacity / 100, erase: false, kind);
        const int Steps = 24;
        for (var i = 0; i <= Steps; i++)
        {
            var t = i / (double)Steps;
            stroke.LineTo(width * (0.1 + (0.8 * t)), (height / 2.0) + (Math.Sin(t * Math.Tau) * height * 0.18), size, defaults.Hardness / 100,
                0.35 + (0.65 * Math.Sin(t * Math.PI)));
        }

        (stroke as IDisposable)?.Dispose();
        return pixels;
    }
}
