using System.Runtime.InteropServices;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>
/// One paint operation (a brush or eraser stroke, a shape, text or a fill) on a layer.
/// Coverage accumulates in an 8-bit stroke mask (max of overlapping dabs, so the stroke opacity is a ceiling
/// and does not build up), and the touched region is recomposited from the pixels before the stroke:
/// result = before ⊕ color × coverage × opacity × selection. The "before" tiles are the undo recorder's,
/// so only touched tiles are ever copied.
/// </summary>
public sealed class PaintStroke : IDisposable
{
    private readonly PixelEditRecorder _recorder;
    private readonly PixelBuffer _target;
    private readonly RasterSelection? _selection;
    private readonly TileGrid _grid;
    private readonly byte[] _mask;
    private readonly uint _color;
    private readonly int _opacity;
    private readonly bool _erase;
    private GCHandle _maskHandle;
    private SKSurface? _maskSurface;
    private double _lastX = double.NaN;
    private double _lastY;
    private double _carry;

    /// <param name="color">Unpremultiplied ARGB.</param>
    /// <param name="opacity">0 to 1, ceiling for the whole stroke.</param>
    public PaintStroke(PixelEditRecorder recorder, RasterSelection? selection, SKColor color, double opacity, bool erase)
    {
        ArgumentNullException.ThrowIfNull(recorder);
        _recorder = recorder;
        _target = recorder.Layer.Pixels;
        _selection = selection;
        _grid = recorder.Grid;
        _mask = new byte[_target.Width * _target.Height];
        _opacity = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        _erase = erase;
        var a = color.Alpha;
        _color = ((uint)a << 24) | ((uint)PixelMath.Mul(color.Red, a) << 16) | ((uint)PixelMath.Mul(color.Green, a) << 8) | PixelMath.Mul(color.Blue, a);
    }

    /// <summary>Union of everything this stroke changed.</summary>
    public PixelRect Touched { get; private set; }

    /// <summary>Round brush dab. <paramref name="hardness"/> 0 (soft) to 1 (hard edge, 1 px antialiasing).</summary>
    public PixelRect Dab(double x, double y, double diameter, double hardness)
    {
        var radius = Math.Max(0.5, diameter / 2);
        var rect = PixelRect.Enclosing(x - radius - 1, y - radius - 1, x + radius + 1, y + radius + 1).Intersect(_grid.Bounds);
        if (rect.IsEmpty)
        {
            return rect;
        }

        var inner = Math.Clamp(hardness, 0, 1) >= 1 ? Math.Max(0, radius - 1) : radius * Math.Clamp(hardness, 0, 1);
        var falloff = Math.Max(radius - inner, 1e-6);
        for (var py = rect.Y; py < rect.Bottom; py++)
        {
            var dy = py + 0.5 - y;
            var row = py * _target.Width;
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
                if (coverage > _mask[row + px])
                {
                    _mask[row + px] = coverage;
                }
            }
        }

        Apply(rect);
        return rect;
    }

    /// <summary>Dabs from the previous point to this one, spaced at a fraction of the diameter.</summary>
    public PixelRect LineTo(double x, double y, double diameter, double hardness)
    {
        if (double.IsNaN(_lastX))
        {
            _lastX = x;
            _lastY = y;
            _carry = 0;
            return Dab(x, y, diameter, hardness);
        }

        var spacing = Math.Max(1, diameter * 0.12);
        var dx = x - _lastX;
        var dy = y - _lastY;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        var changed = PixelRect.Empty;
        var distance = spacing - _carry;
        while (distance <= length)
        {
            var t = distance / length;
            changed = changed.Union(Dab(_lastX + (dx * t), _lastY + (dy * t), diameter, hardness));
            distance += spacing;
        }

        _carry = length - (distance - spacing);
        _lastX = x;
        _lastY = y;
        return changed;
    }

    /// <summary>Adds a filled or stroked path (shapes, text outlines) to the coverage.</summary>
    public PixelRect DrawPath(SKPath path, SKPaint style)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(style);
        var bounds = style.Style == SKPaintStyle.Fill ? path.Bounds : path.ComputeTightBounds();
        var pad = style.Style == SKPaintStyle.Fill ? 1 : (style.StrokeWidth / 2) + style.StrokeMiter + 1;
        var rect = PixelRect.Enclosing(bounds.Left - pad, bounds.Top - pad, bounds.Right + pad, bounds.Bottom + pad).Intersect(_grid.Bounds);
        if (rect.IsEmpty)
        {
            return rect;
        }

        using var paint = style.Clone();
        paint.Color = SKColors.Black;
        paint.Shader = null;
        paint.BlendMode = SKBlendMode.Lighten;
        MaskCanvas().DrawPath(path, paint);
        Apply(rect);
        return rect;
    }

    /// <summary>Adds a ready-made coverage mask (image-sized, e.g. a flood fill region) inside <paramref name="rect"/>.</summary>
    public PixelRect AddMask(byte[] coverage, PixelRect rect)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        rect = rect.Intersect(_grid.Bounds);
        for (var y = rect.Y; y < rect.Bottom; y++)
        {
            var start = (y * _target.Width) + rect.X;
            for (var i = start; i < start + rect.Width; i++)
            {
                if (coverage[i] > _mask[i])
                {
                    _mask[i] = coverage[i];
                }
            }
        }

        Apply(rect);
        return rect;
    }

    private SKCanvas MaskCanvas()
    {
        if (_maskSurface is null)
        {
            _maskHandle = GCHandle.Alloc(_mask, GCHandleType.Pinned);
            _maskSurface = SKSurface.Create(new SKImageInfo(_target.Width, _target.Height, SKColorType.Alpha8, SKAlphaType.Premul),
                _maskHandle.AddrOfPinnedObject(), _target.Width) ?? throw new InvalidOperationException("Could not create the stroke mask.");
        }

        return _maskSurface.Canvas;
    }

    /// <summary>Recomputes <paramref name="rect"/> from the saved "before" tiles and the coverage.</summary>
    private void Apply(PixelRect rect)
    {
        _maskSurface?.Flush();
        _recorder.Touch(rect);
        var pixels = _target.Pixels;
        var colorB = (int)(_color & 0xFF);
        var colorG = (int)((_color >> 8) & 0xFF);
        var colorR = (int)((_color >> 16) & 0xFF);
        var colorA = (int)(_color >> 24);
        foreach (var index in _grid.TilesIn(rect))
        {
            var tile = _grid.TileRect(index);
            var before = _recorder.Before(index);
            var part = tile.Intersect(rect);
            for (var y = part.Y; y < part.Bottom; y++)
            {
                var maskRow = y * _target.Width;
                var beforeRow = (y - tile.Y) * tile.Width * 4;
                var targetRow = y * _target.Stride;
                for (var x = part.X; x < part.Right; x++)
                {
                    var m = _mask[maskRow + x] * _opacity;
                    if (_selection is not null)
                    {
                        m = m * _selection.Mask[maskRow + x] / 255;
                    }

                    m = (m + 127) / 255;
                    var b = beforeRow + ((x - tile.X) * 4);
                    var t = targetRow + (x * 4);
                    if (_erase)
                    {
                        var keep = 255 - m;
                        pixels[t] = PixelMath.Mul(before[b], (byte)keep);
                        pixels[t + 1] = PixelMath.Mul(before[b + 1], (byte)keep);
                        pixels[t + 2] = PixelMath.Mul(before[b + 2], (byte)keep);
                        pixels[t + 3] = PixelMath.Mul(before[b + 3], (byte)keep);
                    }
                    else
                    {
                        var sa = PixelMath.Mul((byte)colorA, (byte)m);
                        var keep = (byte)(255 - sa);
                        pixels[t] = (byte)(PixelMath.Mul((byte)colorB, (byte)m) + PixelMath.Mul(before[b], keep));
                        pixels[t + 1] = (byte)(PixelMath.Mul((byte)colorG, (byte)m) + PixelMath.Mul(before[b + 1], keep));
                        pixels[t + 2] = (byte)(PixelMath.Mul((byte)colorR, (byte)m) + PixelMath.Mul(before[b + 2], keep));
                        pixels[t + 3] = (byte)(sa + PixelMath.Mul(before[b + 3], keep));
                    }
                }
            }
        }

        Touched = Touched.Union(rect);
    }

    public void Dispose()
    {
        _maskSurface?.Dispose();
        if (_maskHandle.IsAllocated)
        {
            _maskHandle.Free();
        }
    }
}
