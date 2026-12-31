using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>
/// The path of a round brush over an image. Coverage accumulates in an 8-bit mask (max of overlapping dabs, so the
/// opacity of the stroke is a ceiling and does not build up); each kind of stroke says what it does with it.
/// </summary>
public abstract class BrushStroke(int width, int height)
{
    private double _lastX = double.NaN;
    private double _lastY;
    private double _carry;
    private double _lastPressure = 1;

    /// <summary>Union of everything this stroke changed.</summary>
    public PixelRect Touched { get; protected set; }

    protected byte[] Coverage { get; } = new byte[width * height];

    protected PixelRect ImageBounds => new(0, 0, width, height);

    /// <summary>Recomputes <paramref name="rect"/> from what was there before the stroke and the coverage.</summary>
    protected abstract void Apply(PixelRect rect);

    /// <summary>Round brush dab. <paramref name="hardness"/> 0 (soft) to 1 (hard edge, 1 px antialiasing).</summary>
    public PixelRect Dab(double x, double y, double diameter, double hardness)
    {
        var radius = Math.Max(0.5, diameter / 2);
        var rect = PixelRect.Enclosing(x - radius - 1, y - radius - 1, x + radius + 1, y + radius + 1).Intersect(ImageBounds);
        if (rect.IsEmpty)
        {
            return rect;
        }

        var inner = Math.Clamp(hardness, 0, 1) >= 1 ? Math.Max(0, radius - 1) : radius * Math.Clamp(hardness, 0, 1);
        var falloff = Math.Max(radius - inner, 1e-6);
        for (var py = rect.Y; py < rect.Bottom; py++)
        {
            var dy = py + 0.5 - y;
            var row = py * width;
            for (var px = rect.X; px < rect.Right; px++)
            {
                var dx = px + 0.5 - x;
                var d = Math.Sqrt((dx * dx) + (dy * dy));
                if (d >= radius)
                {
                    continue;
                }

                var t = d <= inner ? 1 : 1 - ((d - inner) / falloff);
                var coverage = (byte)Math.Round((t * t * (3 - (2 * t))) * 255);
                if (coverage > Coverage[row + px])
                {
                    Coverage[row + px] = coverage;
                }
            }
        }

        Apply(rect);
        return rect;
    }

    /// <summary>Distance between dabs, as a part of the diameter.</summary>
    protected virtual double Spacing => 0.12;

    /// <summary>One mark of the brush. Kinds with a shape or a texture of their own draw something else than a round dab.</summary>
    /// <param name="pressure">0 to 1; 1 without a tablet.</param>
    /// <param name="travel">Length of the last movement of the pointer; 0 for the first mark.</param>
    /// <param name="direction">Unit vector of that movement.</param>
    protected virtual PixelRect Stamp(double x, double y, double diameter, double hardness, double pressure, double travel, (double X, double Y) direction) =>
        Dab(x, y, diameter * (0.2 + (0.8 * pressure)), hardness);

    /// <summary>Marks from the previous point to this one, spaced at a fraction of the diameter.</summary>
    public PixelRect LineTo(double x, double y, double diameter, double hardness, double pressure = 1)
    {
        pressure = Math.Clamp(pressure, 0, 1);
        if (double.IsNaN(_lastX))
        {
            (_lastX, _lastY, _lastPressure) = (x, y, pressure);
            _carry = 0;
            return Stamp(x, y, diameter, hardness, pressure, 0, (1, 0));
        }

        var spacing = Math.Max(1, diameter * Spacing);
        var dx = x - _lastX;
        var dy = y - _lastY;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        var direction = length > 0 ? (dx / length, dy / length) : (1, 0);
        var changed = PixelRect.Empty;
        var distance = spacing - _carry;
        while (distance <= length)
        {
            var t = distance / length;
            var between = _lastPressure + ((pressure - _lastPressure) * t);
            changed = changed.Union(Stamp(_lastX + (dx * t), _lastY + (dy * t), diameter, hardness, between, length, direction));
            distance += spacing;
        }

        _carry = length - (distance - spacing);
        (_lastX, _lastY, _lastPressure) = (x, y, pressure);
        return changed;
    }
}
