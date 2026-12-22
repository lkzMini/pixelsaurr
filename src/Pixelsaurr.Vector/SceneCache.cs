using System.Collections.Concurrent;
using SkiaSharp;

namespace Pixelsaurr.Vector;

/// <summary>
/// Keeps what does not change in a large drawing already painted, a little beyond the edges of the screen, so dragging
/// an object or moving around only copies it (docs/DECISIONS.md D-045). Small drawings are painted directly.
/// </summary>
public sealed class SceneCache
{
    /// <summary>Below this many operations painting costs less than the copy.</summary>
    public const int MinimumOperations = 400;

    private const double Margin = 0.25;
    private const long MaximumPixels = 40_000_000;

    /// <summary>Pictures in the memory of the graphics card can only be freed while drawing; the ones of closed tabs wait here.</summary>
    private static readonly ConcurrentQueue<SKImage> Discarded = new();

    private readonly Lock _lock = new();
    private SKImage? _image;
    private SKPicture? _picture;
    private GRRecordingContext? _context;
    private SKRectI _area;
    private float _scale;
    private SKPoint _offset;

    /// <summary>Whether the last frame was a copy.</summary>
    public bool WasReused { get; private set; }

    /// <summary>Paints <paramref name="scene"/> on the visible part of <paramref name="canvas"/>. Render thread only.</summary>
    public void Draw(SKCanvas canvas, GRRecordingContext? context, SKPicture scene, SKMatrix toCanvas)
    {
        lock (_lock)
        {
            while (Discarded.TryDequeue(out var old))
            {
                old.Dispose();
            }

            var toDevice = canvas.TotalMatrix.PreConcat(toCanvas);
            WasReused = false;
            if (scene.ApproximateOperationCount < MinimumOperations || toDevice.SkewX != 0 || toDevice.SkewY != 0 || toDevice.ScaleX != toDevice.ScaleY)
            {
                Forget();
                Paint(canvas, scene, toCanvas);
                return;
            }

            // The first frame of a drawing or of a zoom level is painted directly: while editing or zooming there is no second one.
            if (_picture != scene || _scale != toDevice.ScaleX || _context != context)
            {
                Forget();
                (_picture, _scale, _context) = (scene, toDevice.ScaleX, context);
                Paint(canvas, scene, toCanvas);
                return;
            }

            var visible = canvas.DeviceClipBounds;
            if (_image is null || !TryCopy(canvas, visible, toDevice))
            {
                Prepare(scene, visible, toDevice);
                if (_image is null || !TryCopy(canvas, visible, toDevice))
                {
                    Paint(canvas, scene, toCanvas);
                }
            }
        }
    }

    /// <summary>Lets go of the memory; it can be called from any thread.</summary>
    public void Release()
    {
        lock (_lock)
        {
            if (_image is { } image)
            {
                Discarded.Enqueue(image);
            }

            (_image, _picture, _context) = (null, null, null);
        }
    }

    private static void Paint(SKCanvas canvas, SKPicture scene, SKMatrix toCanvas)
    {
        canvas.Save();
        canvas.Concat(toCanvas);
        canvas.DrawPicture(scene);
        canvas.Restore();
    }

    /// <summary>Only by whole pixels: anything else would blur the drawing.</summary>
    private bool TryCopy(SKCanvas canvas, SKRectI visible, SKMatrix toDevice)
    {
        var (dx, dy) = (toDevice.TransX - _offset.X, toDevice.TransY - _offset.Y);
        var (x, y) = ((int)MathF.Round(dx), (int)MathF.Round(dy));
        var area = SKRectI.Create(_area.Left + x, _area.Top + y, _area.Width, _area.Height);
        if (MathF.Abs(dx - x) > 0.02f || MathF.Abs(dy - y) > 0.02f || !area.Contains(visible))
        {
            return false;
        }

        canvas.Save();
        canvas.ResetMatrix();
        canvas.DrawImage(_image, area.Left, area.Top);
        canvas.Restore();
        WasReused = true;
        return true;
    }

    private void Prepare(SKPicture scene, SKRectI visible, SKMatrix toDevice)
    {
        _image?.Dispose();
        _image = null;
        var (marginX, marginY) = ((int)(visible.Width * Margin), (int)(visible.Height * Margin));
        var area = new SKRectI(visible.Left - marginX, visible.Top - marginY, visible.Right + marginX, visible.Bottom + marginY);
        if (area.IsEmpty || (long)area.Width * area.Height > MaximumPixels)
        {
            return;
        }

        var info = new SKImageInfo(area.Width, area.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul);
        using var surface = _context is null ? SKSurface.Create(info) : SKSurface.Create(_context, true, info);
        if (surface is null)
        {
            return;
        }

        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Translate(-area.Left, -area.Top);
        Paint(surface.Canvas, scene, toDevice);
        _image = surface.Snapshot();
        (_area, _offset) = (area, new SKPoint(toDevice.TransX, toDevice.TransY));
    }

    private void Forget()
    {
        _image?.Dispose();
        (_image, _picture, _context) = (null, null, null);
    }
}
