using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using SkiaSharp;

namespace Pixelsaurr.Media.Playback;

/// <summary>
/// Draws title clips over a finished picture. The project frame is fitted into the output the same way the picture is
/// (centred, keeping its shape), so a title sits in the same place and at the same size in the preview and the export.
/// Each title is laid out once per size as a small transparent layer and faded when drawn, so a title costs one blit
/// per frame while playing. One thread at a time.
/// </summary>
internal sealed class TitleRenderer : IDisposable
{
    private const int MaxLayers = 16;
    private static readonly ConcurrentDictionary<string, SKTypeface> Typefaces = new(StringComparer.Ordinal);
    private readonly Dictionary<LayerKey, Layer> _layers = [];

    public void Draw(byte[] pixels, int width, int height, PreviewTimeline timeline, IReadOnlyList<PreviewClip> titles, MediaTime time)
    {
        if (titles.Count == 0 || width <= 0 || height <= 0)
        {
            return;
        }

        var frame = ProjectFrame(timeline, width, height);
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            using var surface = SKSurface.Create(info, handle.AddrOfPinnedObject(), width * 4);
            if (surface is null)
            {
                return;
            }

            var canvas = surface.Canvas;
            foreach (var clip in titles)
            {
                if (clip.Title is not { } title)
                {
                    continue;
                }

                var alpha = FadeAlpha(clip, time);
                if (alpha <= 0 || LayerFor(title, frame) is not { } layer)
                {
                    continue;
                }

                using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(alpha * 255)) };
                canvas.DrawImage(layer.Image, layer.X, layer.Y, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
            }

            canvas.Flush();
        }
        finally
        {
            handle.Free();
        }
    }

    public void Clear()
    {
        foreach (var layer in _layers.Values)
        {
            layer.Image.Dispose();
        }

        _layers.Clear();
    }

    public void Dispose() => Clear();

    /// <summary>Where the project frame lands in the output, exactly as <see cref="FrameBlend.OnCanvas"/> places the picture.</summary>
    private static FrameRect ProjectFrame(PreviewTimeline timeline, int width, int height)
    {
        var projectWidth = Math.Max(1, timeline.Width);
        var projectHeight = Math.Max(1, timeline.Height);
        var scale = Math.Min((double)width / projectWidth, (double)height / projectHeight);
        var drawnWidth = Math.Clamp((int)Math.Round(projectWidth * scale), 1, width);
        var drawnHeight = Math.Clamp((int)Math.Round(projectHeight * scale), 1, height);
        return new FrameRect((width - drawnWidth) / 2, (height - drawnHeight) / 2, drawnWidth, drawnHeight, projectHeight);
    }

    private static double FadeAlpha(PreviewClip clip, MediaTime time)
    {
        var local = (time - clip.Start).Ticks;
        var duration = clip.Duration.Ticks;
        var fadeIn = Math.Clamp(clip.FadeIn.Ticks, 0, duration);
        var fadeOut = Math.Clamp(clip.FadeOut.Ticks, 0, duration);
        var alpha = 1.0;
        if (fadeIn > 0)
        {
            alpha = Math.Min(alpha, local / (double)fadeIn);
        }

        if (fadeOut > 0)
        {
            alpha = Math.Min(alpha, (duration - local) / (double)fadeOut);
        }

        return Math.Clamp(alpha, 0, 1);
    }

    private Layer? LayerFor(TitleSettings title, FrameRect frame)
    {
        var key = new LayerKey(title, frame);
        if (_layers.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_layers.Count >= MaxLayers)
        {
            Clear();
        }

        var layer = Build(title, frame);
        if (layer is not null)
        {
            _layers[key] = layer;
        }

        return layer;
    }

    private static Layer? Build(TitleSettings title, FrameRect frame)
    {
        if (string.IsNullOrEmpty(title.Text))
        {
            return null;
        }

        var scale = frame.Height / (double)frame.ProjectHeight;
        var fontSize = title.FontSize * scale;
        if (fontSize <= 0)
        {
            return null;
        }

        using var font = new SKFont(Typeface(title.FontFamily), (float)fontSize) { Subpixel = true };
        var metrics = font.Metrics;
        var lines = title.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var blockHeight = ((lines.Length - 1) * font.Spacing) + (metrics.Descent - metrics.Ascent);
        var firstBaseline = (-blockHeight / 2f) - metrics.Ascent;

        using var path = new SKPath();
        var any = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0)
            {
                continue;
            }

            var lineWidth = font.MeasureText(lines[i]);
            using var glyphs = font.GetTextPath(lines[i], new SKPoint(-lineWidth / 2f, firstBaseline + (i * font.Spacing)));
            path.AddPath(glyphs);
            any = true;
        }

        var glyphBounds = path.Bounds;
        if (!any || glyphBounds.IsEmpty)
        {
            return null;
        }

        var border = title.Border ? (float)(Math.Max(0, title.BorderWidth) * scale) : 0f;
        var blur = Math.Max(1f, (float)fontSize * 0.06f);
        var shadowOffset = Math.Max(1f, (float)fontSize * 0.05f);
        var reach = border + (title.Shadow ? (blur * 3) + shadowOffset : 0) + 2;
        var centerX = (float)(frame.Left + (title.X * frame.Width));
        var centerY = (float)(frame.Top + (title.Y * frame.Height));
        var crop = SKRectI.Round(SKRect.Create(
            centerX + glyphBounds.Left - reach,
            centerY + glyphBounds.Top - reach,
            glyphBounds.Width + (reach * 2),
            glyphBounds.Height + (reach * 2)));
        // Cut at the project frame, not the output: the viewer shows nothing outside it.
        crop = SKRectI.Intersect(crop, new SKRectI(frame.Left, frame.Top, frame.Left + frame.Width, frame.Top + frame.Height));
        if (crop.Width <= 0 || crop.Height <= 0)
        {
            return null;
        }

        using var surface = SKSurface.Create(new SKImageInfo(crop.Width, crop.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface is null)
        {
            return null;
        }

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(centerX - crop.Left, centerY - crop.Top);
        if (title.Shadow && title.ShadowColor.A > 0)
        {
            using var filter = SKImageFilter.CreateBlur(blur / 2f, blur / 2f);
            using var paint = new SKPaint { Color = SkiaColor(title.ShadowColor), IsAntialias = true, ImageFilter = filter };
            canvas.Save();
            canvas.Translate(shadowOffset, shadowOffset);
            canvas.DrawPath(path, paint);
            canvas.Restore();
        }

        if (border > 0 && title.BorderColor.A > 0)
        {
            using var paint = new SKPaint
            {
                Color = SkiaColor(title.BorderColor),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = border * 2,
                StrokeJoin = SKStrokeJoin.Round,
                StrokeCap = SKStrokeCap.Round,
            };
            canvas.DrawPath(path, paint);
        }

        if (title.Color.A > 0)
        {
            using var paint = new SKPaint { Color = SkiaColor(title.Color), IsAntialias = true, Style = SKPaintStyle.Fill };
            canvas.DrawPath(path, paint);
        }

        canvas.Flush();
        return new Layer(surface.Snapshot(), crop.Left, crop.Top);
    }

    private static SKTypeface Typeface(string family) =>
        Typefaces.GetOrAdd(family ?? string.Empty, name => SKTypeface.FromFamilyName(name) ?? SKTypeface.Default);

    private static SKColor SkiaColor(RgbaColor color) => new(color.R, color.G, color.B, color.A);

    private readonly record struct FrameRect(int Left, int Top, int Width, int Height, int ProjectHeight);

    private readonly record struct LayerKey(TitleSettings Title, FrameRect Frame);

    private sealed record Layer(SKImage Image, int X, int Y);
}
