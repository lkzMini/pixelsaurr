using System.Diagnostics;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

/// <summary>What the screen shows of a layer while its opacity is dragged, against what its value says.</summary>
internal static class OpacityBench
{
    private const int Width = 6000;
    private const int Height = 4000;
    private const double Zoom = 0.2;
    private const byte Below = 40;
    private const byte Above = 240;

    public static void Run()
    {
        var photo = new PixelBuffer(Width, Height);
        photo.Fill(Below, Below, Below, 255);
        var drawing = new PixelBuffer(Width, Height);
        drawing.Fill(Above, Above, Above, 255);
        LayerState[] Layers(double opacity) => [new(photo, true, 1, BlendMode.Normal), new(drawing, true, opacity, BlendMode.Normal)];

        using var cache = new CompositeTileCache();
        cache.SetVisible(new PixelRect(0, 0, Width, Height));
        foreach (var opacity in new[] { 0, 0.25, 0.5, 0.75, 1 })
        {
            cache.SetLayers(Layers(opacity), Width, Height);
            cache.WhenIdleAsync().GetAwaiter().GetResult();
            Console.WriteLine($"tiles, still at {opacity:P0}: expected {Expected(opacity)}, shown {string.Join(", ", Shown((canvas, sampling) => cache.Draw(canvas, new PixelRect(0, 0, Width, Height), sampling)).Distinct())}");
        }

        var (frames, mixed, worst) = (0, 0, 0);
        var clock = Stopwatch.StartNew();
        for (var step = 0; step <= 100; step++)
        {
            cache.SetLayers(Layers(step / 100.0), Width, Height);
            while (clock.ElapsedMilliseconds < step * 16)
            {
                Thread.Sleep(1);
            }

            var shown = Shown((canvas, sampling) => cache.Draw(canvas, new PixelRect(0, 0, Width, Height), sampling));
            frames++;
            mixed += shown.Max() - shown.Min() > 1 ? 1 : 0;
            worst = Math.Max(worst, shown.Max(v => Math.Abs(v - Expected(step / 100.0))));
        }

        Console.WriteLine($"tiles, dragging from 0 to 100 % in 1.6 s: {mixed} of {frames} frames mix values, up to {worst} levels away from the right one");
        DragLive(Layers);
        ManyLayers(photo, drawing);
    }

    private static void DragLive(Func<double, LayerState[]> layers)
    {
        using var live = new LiveView();
        var (frames, mixed) = (0, 0);
        var values = new HashSet<int>();
        var clock = Stopwatch.StartNew();
        for (var step = 0; step <= 100; step++)
        {
            live.Show(layers(step / 100.0), Width, Height, new PixelRect(0, 0, Width, Height), Zoom);
            while (clock.ElapsedMilliseconds < step * 16)
            {
                Thread.Sleep(1);
            }

            var shown = Shown((canvas, sampling) => live.Draw(canvas, sampling));
            frames++;
            mixed += shown.Max() - shown.Min() > 1 ? 1 : 0;
            values.UnionWith(shown);
        }

        live.WhenIdleAsync().GetAwaiter().GetResult();
        Console.WriteLine($"live view, the same drag: {mixed} of {frames} frames mix values, {values.Count} different values seen, ends at {Shown((canvas, sampling) => live.Draw(canvas, sampling))[0]} (expected {Above})");
    }

    /// <summary>The time from a new value to its picture with 20 layers: plain, and some with a mask, a shadow or in a faded folder.</summary>
    private static void ManyLayers(PixelBuffer photo, PixelBuffer drawing)
    {
        var part = PixelBuffer.Empty(Width, Height);
        PixelCopy.Write(part, new PixelRect(1000, 1000, 1500, 1000), Enumerable.Repeat((byte)200, 1500 * 1000 * 4).ToArray());
        part.MarkPainted(new PixelRect(1000, 1000, 1500, 1000));
        var plain = Enumerable.Range(0, 20).Select(i => new LayerState(i == 0 ? photo : drawing.Clone(), true, i == 0 ? 1 : 0.3, BlendMode.Normal)).ToArray();
        LayerState[] mixed =
        [
            .. plain.Take(12),
            .. Enumerable.Range(0, 4).Select(_ => new LayerState(drawing.Clone(), true, 0.4, BlendMode.Multiply, Mask: LayerMask.Filled(Width, Height, 128))),
            new LayerState(part, true, 1, BlendMode.Normal, Effects: new LayerEffects(new ShadowEffect(RgbaColor.Black, 0.6, 20, 20, 40), new OutlineEffect(RgbaColor.White, 16))),
            new FolderState([.. plain.Skip(17)], true, 0.5, BlendMode.Normal),
        ];
        foreach (var (name, layers) in new[] { ("20 plain layers", plain), ("20 layers with masks, a shadow and a folder", mixed) })
        {
            using var live = new LiveView();
            var times = new List<double>();
            for (var i = 0; i < 40; i++)
            {
                var clock = Stopwatch.StartNew();
                live.Show([.. layers[..^1], layers[^1] with { Opacity = i / 40.0 }], Width, Height, new PixelRect(0, 0, Width, Height), Zoom);
                live.WhenIdleAsync().GetAwaiter().GetResult();
                times.Add(clock.Elapsed.TotalMilliseconds);
            }

            Console.WriteLine($"live view, {name}: first {times[0]:0} ms, then median {times.Skip(1).Order().ElementAt(19):0.0} ms, worst {times.Skip(1).Max():0.0} ms");
        }
    }

    private static int Expected(double opacity)
    {
        var alpha = Math.Round(opacity * 255) / 255;
        return (int)Math.Round((Above * alpha) + (Below * (1 - alpha)));
    }

    private static List<int> Shown(Action<SKCanvas, SKSamplingOptions> draw)
    {
        const int Scale = 64;
        using var bitmap = new SKBitmap(new SKImageInfo(Width / Scale, Height / Scale, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Scale(1f / Scale);
            draw(canvas, new SKSamplingOptions(SKFilterMode.Nearest));
        }

        return [.. bitmap.Pixels.Select(p => (int)p.Red)];
    }
}
