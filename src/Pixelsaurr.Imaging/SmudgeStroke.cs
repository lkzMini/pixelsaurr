using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>Drags the colors under the pointer along, like a finger on fresh paint.</summary>
public sealed class SmudgeStroke(PixelEditRecorder recorder, RasterSelection? selection, double strength)
    : BrushStroke(recorder.Grid.ImageWidth, recorder.Grid.ImageHeight)
{
    private readonly PixelBuffer _target = recorder.Layer.Pixels;
    private readonly double _strength = Math.Clamp(strength, 0, 1);

    /// <summary>The paint on the tip, premultiplied BGRA; empty until the first mark picks it up.</summary>
    private float[] _carried = [];

    private int _size;

    protected override double Spacing => 0.05;

    protected override void Apply(PixelRect rect) => Touched = Touched.Union(rect);

    protected override PixelRect Stamp(double x, double y, double diameter, double hardness, double pressure, double travel, (double X, double Y) direction)
    {
        var radius = Math.Max(1, diameter / 2);
        var size = (int)Math.Ceiling(radius * 2) + 1;
        var (left, top) = ((int)Math.Floor(x - radius), (int)Math.Floor(y - radius));
        var rect = new PixelRect(left, top, size, size).Intersect(ImageBounds);
        var picksUp = _size != size;
        if (picksUp)
        {
            _size = size;
            _carried = new float[size * size * 4];
        }

        if (rect.IsEmpty)
        {
            return rect;
        }

        if (!picksUp)
        {
            recorder.Touch(rect);
        }

        var pixels = _target.Pixels;
        var inner = radius * Math.Clamp(hardness, 0, 0.99);
        var strength = _strength * (0.3 + (0.7 * pressure));
        for (var py = rect.Y; py < rect.Bottom; py++)
        {
            for (var px = rect.X; px < rect.Right; px++)
            {
                var tip = (((py - top) * size) + (px - left)) * 4;
                var at = (py * _target.Stride) + (px * 4);
                if (picksUp)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        _carried[tip + c] = pixels[at + c];
                    }

                    continue;
                }

                var dx = px + 0.5 - x;
                var dy = py + 0.5 - y;
                var d = Math.Sqrt((dx * dx) + (dy * dy));
                if (d >= radius)
                {
                    continue;
                }

                var t = d <= inner ? 1 : 1 - ((d - inner) / (radius - inner));
                var k = strength * t * t * (3 - (2 * t));
                if (selection is not null)
                {
                    k *= selection.Mask[(py * _target.Width) + px] / 255.0;
                }

                for (var c = 0; c < 4; c++)
                {
                    var under = pixels[at + c];
                    var mixed = under + ((_carried[tip + c] - under) * k);
                    pixels[at + c] = (byte)Math.Round(mixed);
                    _carried[tip + c] = (float)((_carried[tip + c] * strength) + (mixed * (1 - strength)));
                }
            }
        }

        if (picksUp)
        {
            return PixelRect.Empty;
        }

        Apply(rect);
        return rect;
    }
}
