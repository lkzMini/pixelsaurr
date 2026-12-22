using System.Runtime.InteropServices;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>Draws a layer with its shadow and outline, square by square: each one only looks at what is near enough to reach it.</summary>
internal static class LayerEffectsRenderer
{
    private const int TileSize = 512;

    /// <summary>The layer inside <paramref name="rect"/>, without its opacity or blend mode, in images to draw at their place.</summary>
    public static IEnumerable<(SKImage Image, int X, int Y)> Render(LayerState layer, PixelRect rect)
    {
        for (var y = rect.Y; y < rect.Bottom; y += TileSize)
        {
            var row = new List<PixelRect>();
            for (var x = rect.X; x < rect.Right; x += TileSize)
            {
                row.Add(new PixelRect(x, y, TileSize, TileSize).Intersect(rect));
            }

            var images = new SKImage?[row.Count];
            Parallel.For(0, row.Count, i => images[i] = RenderTile(layer, row[i]));
            for (var i = 0; i < images.Length; i++)
            {
                if (images[i] is { } image)
                {
                    using (image)
                    {
                        yield return (image, row[i].X, row[i].Y);
                    }
                }
            }
        }
    }

    public static PixelRect Bounds(LayerState layer) => Parts(layer)
        .Select(p => new PixelRect(p.OffsetX, p.OffsetY, p.Pixels.Width, p.Pixels.Height)).Aggregate((a, b) => a.Union(b)).Inflate(layer.Effects!.Reach());

    private static List<LayerState> Parts(LayerState layer) =>
        [.. LayerPieces.Plain(new LayerPiece(layer.Pixels, 0, 0, layer.Mask), layer.Outside ?? [], layer.OffsetX, layer.OffsetY)];

    private static SKImage? RenderTile(LayerState layer, PixelRect tile)
    {
        var effects = layer.Effects!;
        var area = tile.Inflate(effects.Reach());
        var parts = Parts(layer);
        if (parts.TrueForAll(p => new PixelRect(p.OffsetX, p.OffsetY, p.Pixels.Width, p.Pixels.Height).Intersect(area).IsEmpty))
        {
            return null;
        }

        var content = Compositor.Flatten(parts, area);
        var shape = new byte[area.Width * area.Height];
        var (any, covers) = (false, true);
        for (var i = 0; i < shape.Length; i++)
        {
            shape[i] = content.Pixels[(i * 4) + 3];
            any |= shape[i] != 0;
        }

        if (!any)
        {
            return null;
        }

        for (var y = tile.Y - area.Y; y < tile.Bottom - area.Y && covers; y++)
        {
            covers = !shape.AsSpan((y * area.Width) + tile.X - area.X, tile.Width).ContainsAnyExcept((byte)255);
        }

        using var surface = SKSurface.Create(PinnedPixels.Layout.WithSize(tile.Width, tile.Height));
        var canvas = surface.Canvas;
        canvas.Translate(area.X - tile.X, area.Y - tile.Y);
        if (!covers)
        {
            var outline = effects.Outline is { Width: > 0 } o ? Outline(shape, area.Width, area.Height, (float)o.Width) : null;
            if (effects.Shadow is { } shadow)
            {
                using var blur = shadow.Blur > 0 ? SKImageFilter.CreateBlur((float)shadow.Blur / 2, (float)shadow.Blur / 2) : null;
                using var paint = new SKPaint { Color = Color(shadow.Color, shadow.Opacity), ImageFilter = blur };
                DrawShape(canvas, outline ?? shape, area, (float)shadow.OffsetX, (float)shadow.OffsetY, paint);
            }

            if (outline is not null)
            {
                using var paint = new SKPaint { Color = Color(effects.Outline!.Color, 1) };
                DrawShape(canvas, outline, area, 0, 0, paint);
            }
        }

        using (var pinned = new PinnedPixels(content))
        using (var image = pinned.CreateImage())
        {
            canvas.DrawImage(image, 0, 0);
            canvas.Flush();
        }

        return surface.Snapshot();
    }

    private static SKColor Color(RgbaColor color, double opacity) => new(color.R, color.G, color.B, (byte)Math.Round(color.A * Math.Clamp(opacity, 0, 1)));

    private static void DrawShape(SKCanvas canvas, byte[] shape, PixelRect area, float x, float y, SKPaint paint)
    {
        var handle = GCHandle.Alloc(shape, GCHandleType.Pinned);
        try
        {
            using var image = SKImage.FromPixels(new SKImageInfo(area.Width, area.Height, SKColorType.Alpha8, SKAlphaType.Premul), handle.AddrOfPinnedObject(), area.Width);
            canvas.DrawImage(image, x, y, new SKSamplingOptions(SKFilterMode.Linear), paint);
            canvas.Flush();
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>The shape grown <paramref name="width"/> pixels in every direction, with round corners and smooth edges.</summary>
    private static byte[] Outline(byte[] shape, int width, int height, float size)
    {
        const float Far = 1e12f;
        var distances = new float[shape.Length];
        for (var i = 0; i < shape.Length; i++)
        {
            var missing = Math.Max(0, 0.5f - (shape[i] / 255f));
            distances[i] = shape[i] == 0 ? Far : missing * missing;
        }

        var longest = Math.Max(width, height);
        var (line, result, vertices, limits) = (new float[longest], new float[longest], new int[longest], new float[longest + 1]);
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                line[y] = distances[(y * width) + x];
            }

            Nearest(line, result, vertices, limits, height);
            for (var y = 0; y < height; y++)
            {
                distances[(y * width) + x] = result[y];
            }
        }

        var grown = new byte[shape.Length];
        for (var y = 0; y < height; y++)
        {
            distances.AsSpan(y * width, width).CopyTo(line);
            Nearest(line, result, vertices, limits, width);
            for (var x = 0; x < width; x++)
            {
                var i = (y * width) + x;
                grown[i] = Math.Max(shape[i], (byte)(Math.Clamp(size + 0.5f - MathF.Sqrt(result[x]), 0, 1) * 255));
            }
        }

        return grown;
    }

    /// <summary>
    /// Squared distance to the nearest point, along a line that already has the squared distance across it: the lowest
    /// of the parabolas that start at each position (Felzenszwalb and Huttenlocher, "Distance Transforms of Sampled Functions").
    /// </summary>
    private static void Nearest(float[] values, float[] result, int[] vertices, float[] limits, int count)
    {
        var last = 0;
        vertices[0] = 0;
        (limits[0], limits[1]) = (float.NegativeInfinity, float.PositiveInfinity);
        for (var i = 1; i < count; i++)
        {
            var crossing = Crossing(values, i, vertices[last]);
            while (crossing <= limits[last])
            {
                last--;
                crossing = Crossing(values, i, vertices[last]);
            }

            last++;
            vertices[last] = i;
            (limits[last], limits[last + 1]) = (crossing, float.PositiveInfinity);
        }

        var at = 0;
        for (var i = 0; i < count; i++)
        {
            while (limits[at + 1] < i)
            {
                at++;
            }

            float away = i - vertices[at];
            result[i] = (away * away) + values[vertices[at]];
        }
    }

    private static float Crossing(float[] values, int a, int b) =>
        (float)((values[a] + ((double)a * a) - (values[b] + ((double)b * b))) / (2.0 * (a - b)));
}
