using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>
/// What makes each brush look as it does. The random grain comes from a fixed seed and the place of the pixel, so the
/// same stroke always gives the same picture.
/// </summary>
public sealed partial class PaintStroke
{
    private const int Bristles = 28;

    private readonly BrushKind _kind;
    private readonly Random _random = new(7);
    private double[]? _bristles;
    private double _inkWidth = 1;

    protected override double Spacing => _kind switch
    {
        BrushKind.Ink or BrushKind.Marker or BrushKind.Oil => 0.06,
        BrushKind.Spray => 0.2,
        BrushKind.Airbrush or BrushKind.Watercolor => 0.1,
        _ => 0.12,
    };

    protected override PixelRect Stamp(double x, double y, double diameter, double hardness, double pressure, double travel, (double X, double Y) direction)
    {
        var strength = 0.25 + (0.75 * pressure);
        switch (_kind)
        {
            case BrushKind.Pencil:
                return Textured(x, y, diameter * (0.5 + (0.5 * pressure)), hardness, (px, py, t, _, _) => t * strength * (0.45 + (0.55 * Noise(px, py, 1))));

            case BrushKind.Ink:
                // Without a tablet the line gets thinner the faster it is drawn, as with a nib.
                var wanted = pressure < 1 ? 0.15 + (0.85 * pressure) : Math.Clamp(1.15 - (travel / (diameter * 4)), 0.4, 1);
                _inkWidth += (wanted - _inkWidth) * 0.15;
                return Dab(x, y, diameter * _inkWidth, 1);

            case BrushKind.Airbrush:
                return Textured(x, y, diameter, 0, (_, _, t, _, _) => t * 0.09 * strength, builds: true);

            case BrushKind.Marker:
                return Chisel(x, y, diameter * (0.6 + (0.4 * pressure)));

            case BrushKind.Charcoal:
                return Textured(x, y, diameter * (0.6 + (0.4 * pressure)), hardness, (px, py, t, _, _) =>
                {
                    var grain = (Noise(px, py, 2) * 0.65) + (Noise(px, py, 5) * 0.35);
                    return t * strength * (grain > 0.45 ? 0.35 + (grain * 0.75) : grain * 0.15);
                });

            case BrushKind.Watercolor:
                return Textured(x, y, diameter * (0.7 + (0.3 * pressure)), hardness, (px, py, t, _, _) =>
                    t * strength * 0.05 * (0.3 + (1.4 * Noise(px, py, 7))), builds: true);

            case BrushKind.Oil:
                _bristles ??= [.. Enumerable.Range(0, Bristles).Select(_ => 0.25 + (0.75 * _random.NextDouble()))];
                return Textured(x, y, diameter * (0.6 + (0.4 * pressure)), hardness, (_, _, t, dx, dy) =>
                {
                    // Where the pixel is across the movement says which bristle passes over it.
                    var across = (-direction.Y * dx) + (direction.X * dy);
                    var bristle = (int)Math.Clamp((across + 1) / 2 * Bristles, 0, Bristles - 1);
                    return t * _bristles[bristle] * strength;
                });

            case BrushKind.Spray:
                return Sprayed(x, y, diameter, pressure);

            default:
                return base.Stamp(x, y, diameter, hardness, pressure, travel, direction);
        }
    }

    /// <summary>A round dab whose coverage is what <paramref name="shade"/> says.</summary>
    /// <param name="shade">Pixel, smooth round falloff (0-1) and place inside the dab (-1 to 1); returns 0 to 1.</param>
    /// <param name="builds">Each dab adds to the ones before, instead of the strongest one counting.</param>
    private PixelRect Textured(double x, double y, double diameter, double hardness, Func<int, int, double, double, double, double> shade, bool builds = false)
    {
        var radius = Math.Max(0.5, diameter / 2);
        var rect = PixelRect.Enclosing(x - radius - 1, y - radius - 1, x + radius + 1, y + radius + 1).Intersect(ImageBounds);
        var inner = hardness >= 1 ? Math.Max(0, radius - 1) : radius * Math.Max(0, hardness);
        var falloff = Math.Max(radius - inner, 1e-6);
        for (var py = rect.Y; py < rect.Bottom; py++)
        {
            for (var px = rect.X; px < rect.Right; px++)
            {
                var dx = px + 0.5 - x;
                var dy = py + 0.5 - y;
                var d = Math.Sqrt((dx * dx) + (dy * dy));
                if (d >= radius)
                {
                    continue;
                }

                var t = d <= inner ? 1 : 1 - ((d - inner) / falloff);
                var value = Math.Clamp(shade(px, py, t * t * (3 - (2 * t)), dx / radius, dy / radius), 0, 1);
                Put((py * _target.Width) + px, value, builds);
            }
        }

        if (!rect.IsEmpty)
        {
            Apply(rect);
        }

        return rect;
    }

    /// <summary>A flat tip held at 45 degrees.</summary>
    private PixelRect Chisel(double x, double y, double length)
    {
        var half = Math.Max(1, length / 2);
        var thin = Math.Max(0.7, half * 0.3);
        var rect = PixelRect.Enclosing(x - half - 1, y - half - 1, x + half + 1, y + half + 1).Intersect(ImageBounds);
        for (var py = rect.Y; py < rect.Bottom; py++)
        {
            for (var px = rect.X; px < rect.Right; px++)
            {
                var dx = px + 0.5 - x;
                var dy = py + 0.5 - y;
                var along = Math.Abs(dx - dy) * Math.Sqrt(0.5);
                var across = Math.Abs(dx + dy) * Math.Sqrt(0.5);
                Put((py * _target.Width) + px, Math.Clamp(half - along + 0.5, 0, 1) * Math.Clamp(thin - across + 0.5, 0, 1), builds: false);
            }
        }

        if (!rect.IsEmpty)
        {
            Apply(rect);
        }

        return rect;
    }

    private PixelRect Sprayed(double x, double y, double diameter, double pressure)
    {
        var radius = Math.Max(1, diameter / 2);
        var drop = Math.Max(0.7, diameter * 0.012);
        var drops = (int)Math.Clamp(radius * radius * 0.03 * (0.25 + (0.75 * pressure)), 2, 300);
        var changed = PixelRect.Empty;
        for (var i = 0; i < drops; i++)
        {
            var angle = _random.NextDouble() * Math.Tau;
            var distance = _random.NextDouble() * radius;
            changed = changed.Union(Dab(x + (Math.Cos(angle) * distance), y + (Math.Sin(angle) * distance), drop * 2, 0.7));
        }

        return changed;
    }

    private void Put(int index, double value, bool builds)
    {
        var current = Coverage[index];
        var add = value * 255;
        if (builds)
        {
            if (add > 0)
            {
                Coverage[index] = (byte)Math.Min(255, current + (int)Math.Ceiling(add * (255 - current) / 255));
            }
        }
        else if (add > current)
        {
            Coverage[index] = (byte)Math.Round(add);
        }
    }

    /// <summary>A value from 0 to 1 that depends only on the cell of <paramref name="size"/> pixels, smoothed between cells.</summary>
    private static double Noise(int x, int y, int size)
    {
        var (cx, cy) = (x / size, y / size);
        var (fx, fy) = ((x % size) / (double)size, (y % size) / (double)size);
        var top = Cell(cx, cy) + ((Cell(cx + 1, cy) - Cell(cx, cy)) * fx);
        var bottom = Cell(cx, cy + 1) + ((Cell(cx + 1, cy + 1) - Cell(cx, cy + 1)) * fx);
        return top + ((bottom - top) * fy);

        static double Cell(int a, int b)
        {
            var hash = unchecked((uint)((a * 374761393) + (b * 668265263)));
            hash = unchecked((hash ^ (hash >> 13)) * 1274126177);
            return (hash ^ (hash >> 16)) / (double)uint.MaxValue;
        }
    }
}
