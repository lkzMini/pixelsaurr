using Pixelsaurr.App.Controls;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>The brush over the mark of the background, in pixels of the picture.</summary>
public sealed record MarkStroke(SKPath Path, double Width, bool Adds);

/// <summary>
/// One frame of tool feedback drawn over the image (selection outline, brush outline, crop frame, shape preview).
/// Built on the UI thread from immutable data and drawn on the render thread, possibly more than once,
/// so the paths it holds are never mutated or disposed here (the finalizer releases them).
/// </summary>
public sealed class RasterOverlay(Viewport viewport) : ICanvasOverlay
{
    private static readonly SKPathEffect Dash = SKPathEffect.CreateDash([4, 4], 0);
    private static readonly SKColor MarkColor = new(255, 40, 70, 120);
    private readonly List<Action<SKCanvas>> _parts = [];
    private readonly SKMatrix _toScreen = SKMatrix.CreateScaleTranslation((float)viewport.Zoom, (float)viewport.Zoom, (float)viewport.OffsetX, (float)viewport.OffsetY);

    public bool IsEmpty => _parts.Count == 0;

    public void Draw(SKCanvas canvas)
    {
        foreach (var part in _parts)
        {
            part(canvas);
        }
    }

    /// <summary>1-pixel black and white dashed outline of a path in image coordinates.</summary>
    public void Outline(SKPath imagePath, float dx = 0, float dy = 0)
    {
        var screen = new SKPath();
        imagePath.Transform(SKMatrix.CreateTranslation(dx, dy).PostConcat(_toScreen), screen);
        _parts.Add(canvas =>
        {
            using var white = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            using var black = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 1, PathEffect = Dash, IsAntialias = false };
            canvas.DrawPath(screen, white);
            canvas.DrawPath(screen, black);
        });
    }

    /// <summary>
    /// A colour over what an image marks by its opacity, stretched to the size of the picture, and over what is being
    /// painted. The strokes that take away show the picture again.
    /// </summary>
    public void Tint(SKImage? mask, int width, int height, IReadOnlyList<MarkStroke> strokes)
    {
        var place = _toScreen.MapRect(SKRect.Create(width, height));
        _parts.Add(canvas =>
        {
            using var paint = new SKPaint { Color = MarkColor };
            if (strokes.Count == 0)
            {
                Mark();
                return;
            }

            canvas.SaveLayer();
            Mark();
            canvas.ClipRect(place);
            canvas.Concat(_toScreen);
            foreach (var stroke in strokes)
            {
                using var brush = new SKPaint
                {
                    Color = MarkColor,
                    BlendMode = stroke.Adds ? SKBlendMode.Src : SKBlendMode.Clear,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)stroke.Width,
                    StrokeCap = SKStrokeCap.Round,
                    StrokeJoin = SKStrokeJoin.Round,
                    IsAntialias = true,
                };
                canvas.DrawPath(stroke.Path, brush);
            }

            canvas.Restore();

            void Mark()
            {
                if (mask is not null)
                {
                    canvas.DrawImage(mask, place, new SKSamplingOptions(SKFilterMode.Linear), paint);
                }
            }
        });
    }

    /// <summary>Circle of the brush size around the pointer.</summary>
    public void BrushOutline(double x, double y, double diameter)
    {
        var center = _toScreen.MapPoint((float)x, (float)y);
        var radius = (float)Math.Max(diameter * viewport.Zoom / 2, 1.5);
        _parts.Add(canvas =>
        {
            using var dark = new SKPaint { Color = new SKColor(0, 0, 0, 160), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            using var light = new SKPaint { Color = new SKColor(255, 255, 255, 200), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            canvas.DrawCircle(center, radius, dark);
            canvas.DrawCircle(center, radius + 1, light);
        });
    }

    /// <summary>Where the clone tool copies from: a circle with a cross.</summary>
    public void CloneSource(double x, double y, double diameter)
    {
        BrushOutline(x, y, diameter);
        var center = _toScreen.MapPoint((float)x, (float)y);
        _parts.Add(canvas =>
        {
            using var dark = new SKPaint { Color = new SKColor(0, 0, 0, 200), Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            using var light = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            foreach (var paint in (ReadOnlySpan<SKPaint>)[dark, light])
            {
                canvas.DrawLine(center.X - 7, center.Y, center.X + 7, center.Y, paint);
                canvas.DrawLine(center.X, center.Y - 7, center.X, center.Y + 7, paint);
            }
        });
    }

    /// <summary>Shape preview painted in image space (so stroke widths scale with the zoom).</summary>
    public void Shape(SKPath imagePath, SKColor color, double opacity, SKPaintStyle style, float strokeWidth, SKStrokeCap cap, SKStrokeJoin join = SKStrokeJoin.Miter)
    {
        var path = new SKPath(imagePath);
        _parts.Add(canvas =>
        {
            using var paint = new SKPaint
            {
                Color = color.WithAlpha((byte)(color.Alpha * Math.Clamp(opacity, 0, 1))),
                Style = style,
                StrokeWidth = strokeWidth,
                StrokeCap = cap,
                StrokeJoin = join,
                IsAntialias = true,
            };
            canvas.Save();
            canvas.Concat(_toScreen);
            canvas.DrawPath(path, paint);
            canvas.Restore();
        });
    }

    /// <summary>What stays of a turned image, with a grid to compare with.</summary>
    public void StraightenFrame(SKRect imageRect, int imageWidth, int imageHeight)
    {
        var rect = _toScreen.MapRect(imageRect);
        var around = _toScreen.MapRect(SKRect.Create(0, 0, imageWidth, imageHeight));
        around.Inflate(around.Width, around.Height);
        _parts.Add(canvas =>
        {
            using var shade = new SKPaint { Color = new SKColor(0, 0, 0, 140) };
            canvas.Save();
            canvas.ClipRect(rect, SKClipOperation.Difference);
            canvas.DrawRect(around, shade);
            canvas.Restore();
            using var line = new SKPaint { Color = new SKColor(255, 255, 255, 90), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            var step = Math.Max(rect.Width, rect.Height) / 10;
            for (var x = rect.MidX % step; x < rect.Right; x += step)
            {
                if (x > rect.Left)
                {
                    canvas.DrawLine(x, rect.Top, x, rect.Bottom, line);
                }
            }

            for (var y = rect.MidY % step; y < rect.Bottom; y += step)
            {
                if (y > rect.Top)
                {
                    canvas.DrawLine(rect.Left, y, rect.Right, y, line);
                }
            }

            using var border = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
            canvas.DrawRect(rect, border);
        });
    }

    /// <summary>The line that the user draws along the horizon.</summary>
    public void Level(double x0, double y0, double x1, double y1)
    {
        var (from, to) = (_toScreen.MapPoint((float)x0, (float)y0), _toScreen.MapPoint((float)x1, (float)y1));
        _parts.Add(canvas =>
        {
            using var dark = new SKPaint { Color = new SKColor(0, 0, 0, 200), Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
            using var light = new SKPaint { Color = new SKColor(0xFF, 0xC1, 0x07), Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
            canvas.DrawLine(from, to, dark);
            canvas.DrawLine(from, to, light);
        });
    }

    private static readonly SKColor HandleColor = new(0x3D, 0x8B, 0xFD);

    /// <summary>The box around what is chosen: its corners in order and, when it can be changed, the handles and the one to turn it.</summary>
    public void TransformBox(IReadOnlyList<Point2> corners, IReadOnlyList<Point2> handles, Point2? turn)
    {
        var frame = new SKPath();
        frame.AddPoly([.. corners.Select(ToScreen)]);
        SKPoint[] grips = [.. handles.Select(ToScreen)];
        SKPoint? knob = turn is { } t ? ToScreen(t) : null;
        var angle = (float)(Math.Atan2(corners[1].Y - corners[0].Y, corners[1].X - corners[0].X) * 180 / Math.PI);
        var top = ToScreen(Point2.Lerp(corners[0], corners[1], 0.5));
        _parts.Add(canvas =>
        {
            using var dark = new SKPaint { Color = new SKColor(0, 0, 0, 110), Style = SKPaintStyle.Stroke, StrokeWidth = 3, IsAntialias = true };
            using var line = new SKPaint { Color = HandleColor, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = true };
            using var fill = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawPath(frame, dark);
            canvas.DrawPath(frame, line);
            if (knob is { } end)
            {
                canvas.DrawLine(top, end, line);
                canvas.DrawCircle(end, 6, fill);
                canvas.DrawCircle(end, 6, line);
            }

            foreach (var grip in grips)
            {
                canvas.Save();
                canvas.RotateDegrees(angle, grip.X, grip.Y);
                var square = SKRect.Create(grip.X - 5, grip.Y - 5, 10, 10);
                canvas.DrawRect(square, fill);
                canvas.DrawRect(square, line);
                canvas.Restore();
            }
        });
    }

    /// <summary>Lines that say what something is being lined up with, all over the view.</summary>
    public void Guides(IEnumerable<double> columns, IEnumerable<double> rows)
    {
        float[] xs = [.. columns.Select(x => ToScreen(new Point2(x, 0)).X)];
        float[] ys = [.. rows.Select(y => ToScreen(new Point2(0, y)).Y)];
        _parts.Add(canvas =>
        {
            using var line = new SKPaint { Color = new SKColor(0xFF, 0x3D, 0xA5), Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
            var area = canvas.LocalClipBounds;
            foreach (var x in xs)
            {
                canvas.DrawLine(x, area.Top, x, area.Bottom, line);
            }

            foreach (var y in ys)
            {
                canvas.DrawLine(area.Left, y, area.Right, y, line);
            }
        });
    }

    private SKPoint ToScreen(Point2 p) => _toScreen.MapPoint((float)p.X, (float)p.Y);

    /// <summary>Crop frame: darkens outside the kept area and draws rule-of-thirds guides.</summary>
    /// <param name="whole">What there was to crop.</param>
    public void CropFrame(SKRect imageRect, SKRect whole)
    {
        var rect = _toScreen.MapRect(imageRect);
        var image = _toScreen.MapRect(whole);
        _parts.Add(canvas =>
        {
            using var shade = new SKPaint { Color = new SKColor(0, 0, 0, 140) };
            canvas.Save();
            canvas.ClipRect(rect, SKClipOperation.Difference);
            canvas.DrawRect(image, shade);
            canvas.Restore();
            using var line = new SKPaint { Color = new SKColor(255, 255, 255, 110), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            for (var i = 1; i < 3; i++)
            {
                var x = rect.Left + (rect.Width * i / 3);
                var y = rect.Top + (rect.Height * i / 3);
                canvas.DrawLine(x, rect.Top, x, rect.Bottom, line);
                canvas.DrawLine(rect.Left, y, rect.Right, y, line);
            }

            using var border = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
            canvas.DrawRect(rect, border);
            using var edge = new SKPaint { Color = new SKColor(0, 0, 0, 160), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            using var handle = new SKPaint { Color = SKColors.White };
            foreach (var x in (ReadOnlySpan<float>)[rect.Left, rect.MidX, rect.Right])
            {
                foreach (var y in (ReadOnlySpan<float>)[rect.Top, rect.MidY, rect.Bottom])
                {
                    if (x != rect.MidX || y != rect.MidY)
                    {
                        var square = SKRect.Create(x - 4, y - 4, 8, 8);
                        canvas.DrawRect(square, handle);
                        canvas.DrawRect(square, edge);
                    }
                }
            }
        });
    }
}
