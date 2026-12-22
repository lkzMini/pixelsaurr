using System.Runtime.CompilerServices;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

/// <summary>Draws a vector scene in document coordinates onto any Skia canvas (screen, PNG, PDF).</summary>
public sealed class SceneRenderer
{
    private static readonly ConditionalWeakTable<byte[], SKImage> Images = new();

    private readonly VectorDocument _document;

    public SceneRenderer(VectorDocument document)
    {
        _document = document;
    }

    /// <summary>Nodes left out of the drawing (drawn separately while they are being dragged).</summary>
    public IReadOnlySet<VectorNode>? Excluded { get; init; }

    /// <summary>When set, only these nodes (and their descendants) are drawn.</summary>
    public IReadOnlySet<VectorNode>? Only { get; init; }

    /// <summary>Text is drawn as glyphs (so PDF embeds the font) unless this is set.</summary>
    public bool TextAsPaths { get; init; }

    public void Draw(SKCanvas canvas) => DrawChildren(canvas, _document.Root, Only is null);

    public void Draw(SKCanvas canvas, VectorNode node) => DrawNode(canvas, node, true);

    /// <summary>Records the scene into a picture (cheap to replay on every pan and zoom).</summary>
    public SKPicture Record(Rect2 cull)
    {
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(cull.ToSkia());
        Draw(canvas);
        return recorder.EndRecording();
    }

    private void DrawChildren(SKCanvas canvas, VectorGroup group, bool included)
    {
        foreach (var child in group.Children)
        {
            DrawNode(canvas, child, included);
        }
    }

    private void DrawNode(SKCanvas canvas, VectorNode node, bool included)
    {
        if (!node.IsVisible || node.Opacity <= 0 || Excluded?.Contains(node) == true)
        {
            return;
        }

        included |= Only?.Contains(node) == true;
        if (!included && node is VectorShape)
        {
            return;
        }

        canvas.Save();
        if (!node.Transform.IsIdentity)
        {
            canvas.Concat(node.Transform.ToSkia());
        }

        switch (node)
        {
            case VectorGroup group:
                var layered = node.Opacity < 1 && included;
                if (layered)
                {
                    canvas.SaveLayer(new SKPaint { Color = SKColors.White.WithAlpha(Alpha(node.Opacity)) });
                }

                DrawChildren(canvas, group, included);
                if (layered)
                {
                    canvas.Restore();
                }

                break;
            case VectorShape shape:
                DrawShape(canvas, shape);
                break;
        }

        canvas.Restore();
    }

    private void DrawShape(SKCanvas canvas, VectorShape shape)
    {
        var geometry = shape.Geometry;
        var style = shape.Style;
        var hasFill = style.Fill is not null && geometry.CanFill;
        var hasStroke = style.Stroke is { Width: > 0 };
        if (geometry is ImageGeometry image)
        {
            DrawImage(canvas, image, shape.Opacity);
            return;
        }

        if (!hasFill && !hasStroke)
        {
            return;
        }

        var opacity = shape.Opacity;
        var layered = opacity < 1 && hasFill && hasStroke;
        if (layered)
        {
            canvas.SaveLayer(new SKPaint { Color = SKColors.White.WithAlpha(Alpha(opacity)) });
            opacity = 1;
        }

        var bounds = GeometryBuilder.LocalBounds(geometry);
        if (hasFill)
        {
            using var fill = CreatePaint(style.Fill!, bounds, opacity);
            fill.Style = SKPaintStyle.Fill;
            if (geometry is TextGeometry text && !TextAsPaths)
            {
                DrawText(canvas, text, fill);
            }
            else
            {
                canvas.DrawPath(GeometryBuilder.Path(geometry), fill);
            }
        }

        if (hasStroke)
        {
            using var stroke = CreateStrokePaint(style.Stroke!, bounds, opacity);
            canvas.DrawPath(GeometryBuilder.Path(geometry), stroke);
        }

        if (layered)
        {
            canvas.Restore();
        }
    }

    private static void DrawText(SKCanvas canvas, TextGeometry text, SKPaint paint)
    {
        using var font = TextLayout.Font(text);
        foreach (var (line, origin) in TextLayout.Layout(text, font))
        {
            canvas.DrawText(line, origin, font, paint);
        }
    }

    private void DrawImage(SKCanvas canvas, ImageGeometry geometry, double opacity)
    {
        if (!_document.Images.TryGetValue(geometry.ImageId, out var bytes))
        {
            return;
        }

        var image = Images.GetValue(bytes, b => SKImage.FromEncodedData(b) ?? SKImage.Create(new SKImageInfo(1, 1)));
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(Alpha(opacity)) };
        canvas.DrawImage(image, SKRect.Create((float)geometry.Width, (float)geometry.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }

    public static SKImage? DecodeImage(VectorDocument document, string imageId) =>
        document.Images.TryGetValue(imageId, out var bytes) ? Images.GetValue(bytes, b => SKImage.FromEncodedData(b) ?? SKImage.Create(new SKImageInfo(1, 1))) : null;

    public static SKPaint CreateStrokePaint(StrokeStyle stroke, Rect2 bounds, double opacity)
    {
        var paint = CreatePaint(stroke.Paint, bounds, opacity);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = (float)stroke.Width;
        paint.StrokeCap = stroke.Cap.ToSkia();
        paint.StrokeJoin = stroke.Join.ToSkia();
        paint.StrokeMiter = (float)stroke.MiterLimit;
        if (stroke.Dash.Count > 0 && stroke.Dash.Any(d => d > 0))
        {
            var intervals = (stroke.Dash.Count % 2 == 0 ? stroke.Dash : stroke.Dash.Concat(stroke.Dash)).Select(d => (float)Math.Max(0.01, d)).ToArray();
            paint.PathEffect = SKPathEffect.CreateDash(intervals, 0);
        }

        return paint;
    }

    /// <summary>A paint whose gradient coordinates (0..1) are mapped onto <paramref name="bounds"/>, like SVG's objectBoundingBox.</summary>
    public static SKPaint CreatePaint(VectorPaint source, Rect2 bounds, double opacity)
    {
        var paint = new SKPaint { IsAntialias = true };
        switch (source)
        {
            case SolidPaint solid:
                paint.Color = solid.Color.ToSkia();
                break;
            case GradientPaint gradient:
                var colors = gradient.Stops.Select(s => s.Color.ToSkia()).ToArray();
                var positions = gradient.Stops.Select(s => (float)Math.Clamp(s.Offset, 0, 1)).ToArray();
                var box = SKMatrix.CreateScale((float)Math.Max(bounds.Width, 1e-6), (float)Math.Max(bounds.Height, 1e-6))
                    .PostConcat(SKMatrix.CreateTranslation((float)bounds.X, (float)bounds.Y));
                paint.Shader = gradient switch
                {
                    LinearGradientPaint l => SKShader.CreateLinearGradient(l.Start.ToSkia(), l.End.ToSkia(), colors, positions, SKShaderTileMode.Clamp, box),
                    RadialGradientPaint r => SKShader.CreateRadialGradient(r.Center.ToSkia(), (float)r.Radius, colors, positions, SKShaderTileMode.Clamp, box),
                    _ => null,
                };
                break;
        }

        if (opacity < 1)
        {
            paint.ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White.WithAlpha(Alpha(opacity)), SKBlendMode.DstIn);
        }

        return paint;
    }

    private static byte Alpha(double opacity) => (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
}
