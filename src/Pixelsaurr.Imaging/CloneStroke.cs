using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>
/// A brush stroke that paints with another part of the same layer, at a fixed distance. It always copies what was there
/// before the stroke, so crossing its own source does not repeat it. Nothing is painted from outside the image.
/// </summary>
public sealed class CloneStroke(PixelEditRecorder recorder, RasterSelection? selection, int offsetX, int offsetY, double opacity)
    : BrushStroke(recorder.Grid.ImageWidth, recorder.Grid.ImageHeight)
{
    private readonly PixelBuffer _target = recorder.Layer.Pixels;
    private readonly int _opacity = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);

    protected override void Apply(PixelRect rect)
    {
        rect = rect.Intersect(new PixelRect(-offsetX, -offsetY, _target.Width, _target.Height));
        if (rect.IsEmpty)
        {
            return;
        }

        recorder.Touch(rect);
        var before = new byte[rect.Width * 4];
        var source = new byte[rect.Width * 4];
        for (var y = rect.Y; y < rect.Bottom; y++)
        {
            recorder.ReadBefore(rect.X, y, before);
            recorder.ReadBefore(rect.X + offsetX, y + offsetY, source);
            var row = y * _target.Width;
            var target = _target.Pixels.AsSpan((row + rect.X) * 4, rect.Width * 4);
            for (var x = 0; x < rect.Width; x++)
            {
                var m = Coverage[row + rect.X + x] * _opacity;
                if (selection is not null)
                {
                    m = m * selection.Mask[row + rect.X + x] / 255;
                }

                m = (m + 127) / 255;
                for (var c = x * 4; c < (x * 4) + 4; c++)
                {
                    target[c] = PixelMath.Mix(before[c], source[c], m);
                }
            }
        }

        Touched = Touched.Union(rect);
    }
}
