using System.Diagnostics;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using Pixelsaurr.Vector;
using SkiaSharp;

/// <summary>
/// The 2000-object illustration benchmark (docs/PROGRESS.md, "Metrics per phase"). Frames are drawn on the CPU into
/// a 1366 × 768 surface, the reference laptop's screen: the app draws on the GPU, so these are upper bounds.
/// </summary>
internal static class VectorBench
{
    private const int ScreenWidth = 1366;
    private const int ScreenHeight = 768;

    public static async Task RunAsync(string? savePath)
    {
        var document = BuildScene(2000, new Random(42));
        var shapes = document.AllNodes().OfType<VectorShape>().ToList();
        Console.WriteLine($"Scene: {shapes.Count} shapes, {document.AllNodes().OfType<VectorGroup>().Count() - document.Layers.Count} groups, artboard {document.Artboard.Width} × {document.Artboard.Height}");
        var cull = new Rect2(0, 0, document.Artboard.Width, document.Artboard.Height).Inflate(100_000);

        Time("record scene picture (after any edit)", 7, () => new SceneRenderer(document).Record(cull).Dispose());
        using var still = new SceneRenderer(document).Record(cull);
        using (var cpu = SKSurface.Create(new SKImageInfo(ScreenWidth, ScreenHeight, SKColorType.Bgra8888, SKAlphaType.Premul))!)
        {
            Console.WriteLine("-- CPU (software raster, the fallback when there is no GPU)");
            Frames(document, still, cull, cpu, null);
        }

        if (OperatingSystem.IsWindows())
        {
            using var angle = HeadlessAngle.TryCreate();
            GpuFrames(document, still, cull, angle?.Context, angle?.Renderer);
        }
        else
        {
            using var gl = HeadlessGl.TryCreate();
            GpuFrames(document, still, cull, gl?.Context, gl?.Renderer);
        }

        Console.WriteLine("-- Selection (CPU, independent of the renderer)");
        var random = new Random(7);
        var clicks = new List<double>();
        for (var i = 0; i < 300; i++)
        {
            var point = new Point2(random.NextDouble() * document.Artboard.Width, random.NextDouble() * document.Artboard.Height);
            var sw = Stopwatch.StartNew();
            _ = SceneQuery.HitTest(document, point, 4 / 0.6);
            clicks.Add(sw.Elapsed.TotalMilliseconds);
        }

        Report("click selection (hit test)", clicks);
        Time("marquee over a quarter of the artboard", 9, () => _ = SceneQuery.Marquee(document, new Rect2(0, 0, document.Artboard.Width / 2, document.Artboard.Height / 2)).Count());

        if (savePath is not null)
        {
            await new Pixelsaurr.Core.Projects.ProjectSerializer(new SkiaRasterCodec(), "bench")
                .SaveAsync(Pixelsaurr.Core.Projects.ProjectSerializer.CreateSnapshot(document), savePath);
            Console.WriteLine($"Wrote {savePath}");
        }
    }


    private static void GpuFrames(VectorDocument document, SKPicture still, Rect2 cull, GRContext? context, string? renderer)
    {
        if (context is null)
        {
            Console.WriteLine("-- GPU: no graphics context without a window; GPU frames skipped");
            return;
        }

        Console.WriteLine($"-- GPU ({renderer}, through Skia like the app)");
        using var gpu = SKSurface.Create(context, false, new SKImageInfo(ScreenWidth, ScreenHeight, SKColorType.Rgba8888, SKAlphaType.Premul))!;
        Frames(document, still, cull, gpu, context);
        CompareWithDirect(still, gpu, context);
    }

    /// <summary>The copy has to look like painting everything again, on this graphics card too.</summary>
    private static void CompareWithDirect(SKPicture still, SKSurface gpu, GRContext context)
    {
        var cache = new SceneCache();
        for (var i = 0; i < 4; i++)
        {
            Frame(gpu, context, cache, still, null, 0.6, -i * 15, -i * 7);
        }

        using var copied = SKBitmap.FromImage(gpu.Snapshot());
        Frame(gpu, context, null, still, null, 0.6, -45, -21);
        using var direct = SKBitmap.FromImage(gpu.Snapshot());
        var different = copied.Pixels.Zip(direct.Pixels).Count(p =>
            Math.Abs(p.First.Red - p.Second.Red) > 8 || Math.Abs(p.First.Green - p.Second.Green) > 8 || Math.Abs(p.First.Blue - p.Second.Blue) > 8);
        Console.WriteLine($"  copy against painting again: {different} of {ScreenWidth * ScreenHeight} pixels differ (reused: {cache.WasReused})");
        cache.Release();
    }

    private static void Frames(VectorDocument document, SKPicture still, Rect2 cull, SKSurface surface, GRContext? gpu)
    {

        foreach (var zoom in new[] { 0.6, 1.0, 4.0 })
        {
            foreach (var cache in new[] { null, new SceneCache() })
            {
                var frames = new List<double>();
                for (var i = 0; i < 30; i++)
                {
                    var sw = Stopwatch.StartNew();
                    Frame(surface, gpu, cache, still, null, zoom, -i * 15, -i * 7);
                    frames.Add(sw.Elapsed.TotalMilliseconds);
                }

                Report($"pan at {zoom * 100:0} %, {(cache is null ? "painting all" : "as in the app")}", frames);
                cache?.Release();
            }
        }

        var random = new Random(7);
        var shapes = document.AllNodes().OfType<VectorShape>().ToList();
        foreach (var count in new[] { 1, 200 })
        {
            var moving = shapes.OrderBy(_ => random.Next()).Take(count).Cast<VectorNode>().ToHashSet();
            var originals = moving.ToDictionary(n => n, n => n.Transform);
            var startSw = Stopwatch.StartNew();
            using var stillWithout = new SceneRenderer(document) { Excluded = moving }.Record(cull);
            var start = startSw.Elapsed.TotalMilliseconds;
            var moves = new List<double>();
            var cache = new SceneCache();
            for (var i = 1; i <= 60; i++)
            {
                var sw = Stopwatch.StartNew();
                foreach (var (node, original) in originals)
                {
                    node.Transform = original * Matrix2D.Translation(i * 3, i * 2);
                }

                using var live = new SceneRenderer(document) { Only = moving }.Record(cull);
                Frame(surface, gpu, cache, stillWithout, live, 0.6, 0, 0);
                moves.Add(sw.Elapsed.TotalMilliseconds);
            }

            cache.Release();
            foreach (var (node, original) in originals)
            {
                node.Transform = original;
            }

            Console.WriteLine($"  drag start with {count} object(s): {start:0.0} ms (scene re-recorded without them)");
            Report($"drag {count} object(s), per pointer move", moves);
        }

    }

    /// <summary>One canvas frame; on the GPU it waits for the GPU to finish, so the time is the real cost.</summary>
    private static void Frame(SKSurface surface, GRContext? gpu, SceneCache? cache, SKPicture still, SKPicture? live, double zoom, double dx, double dy)
    {
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0x3A, 0x3A, 0x3E));
        var place = SKMatrix.CreateScaleTranslation((float)zoom, (float)zoom, (float)dx, (float)dy);
        cache?.Draw(canvas, gpu, still, place);
        canvas.Save();
        canvas.Concat(place);
        if (cache is null)
        {
            canvas.DrawPicture(still);
        }

        if (live is not null)
        {
            canvas.DrawPicture(live);
        }

        canvas.Restore();
        if (gpu is not null)
        {
            gpu.Flush(submit: true, synchronous: true);
            return;
        }

        surface.Flush();
        using var pixels = surface.PeekPixels();
        _ = pixels.GetPixelColor(0, 0);
    }

    /// <summary>
    /// 2000 objects on a 1920 × 1080 artboard: rectangles (some rounded), ellipses, stars, Bézier paths and some text,
    /// a fifth with gradients, most stroked, a tenth rotated, and every 50 objects grouped.
    /// </summary>
    public static VectorDocument BuildScene(int count, Random random)
    {
        var document = VectorDocument.CreateBlank("2000 objects", Artboard.Presets[3], "Layer 1");
        document.Layers.Add(new VectorGroup("Layer 2"));
        RgbaColor Color() => new((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)(random.Next(4) == 0 ? 160 : 255));
        for (var i = 0; i < count; i++)
        {
            var size = 10 + (random.NextDouble() * 80);
            ShapeGeometry geometry = (i % 10) switch
            {
                0 or 1 or 2 => new RectangleGeometry(size, size * 0.7, random.Next(3) == 0 ? 6 : 0),
                3 or 4 => new EllipseGeometry(size, size * 0.8),
                5 => new PolygonGeometry(5, size / 2, IsStar: true, InnerRatio: 0.45),
                6 or 7 or 8 => new PathGeometry([new PathFigure(
                [
                    new PathNode(new Point2(0, 0), new Point2(0, 0), new Point2(size * 0.3, -size * 0.4), NodeKind.Corner),
                    new PathNode(new Point2(size, size * 0.2), new Point2(size * 0.8, -size * 0.3), new Point2(size * 1.2, size * 0.7), NodeKind.Smooth),
                    new PathNode(new Point2(size * 0.2, size), new Point2(size * 0.8, size * 1.1), new Point2(size * 0.2, size)),
                ], IsClosed: random.Next(2) == 0)]),
                _ => i % 20 == 9 ? new TextGeometry("Pixelsaurr " + i, "DejaVu Sans", 10 + random.Next(20)) : new LineGeometry(new Point2(0, 0), new Point2(size, size / 3)),
            };
            VectorPaint? fill = random.Next(5) == 0
                ? LinearGradientPaint.Between(Color(), Color(), random.Next(360))
                : new SolidPaint(Color());
            var stroke = random.Next(4) == 0 ? null : StrokeStyle.Solid(Color(), 0.5 + (random.NextDouble() * 3));
            var transform = Matrix2D.Translation(random.NextDouble() * 1850, random.NextDouble() * 1030);
            if (random.Next(10) == 0)
            {
                transform = Matrix2D.Rotation(random.Next(360)) * transform;
            }

            var shape = new VectorShape($"Object {i}", geometry, new ShapeStyle(fill, stroke ?? (geometry.CanFill ? null : StrokeStyle.Solid(RgbaColor.Black, 1)))) { Transform = transform };
            var layer = document.LayerAt((i / 50) % 2);
            if (i % 50 < 5)
            {
                if (i % 50 == 0)
                {
                    layer.Children.Add(new VectorGroup($"Group {i / 50}"));
                }

                ((VectorGroup)layer.Children.Last(n => n is VectorGroup)).Children.Add(shape);
            }
            else
            {
                layer.Children.Add(shape);
            }
        }

        return document;
    }

    private static void Time(string name, int runs, Action action)
    {
        var times = new List<double>();
        for (var i = 0; i < runs; i++)
        {
            var sw = Stopwatch.StartNew();
            action();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        Report(name, times);
    }

    private static void Report(string name, List<double> times)
    {
        times.Sort();
        Console.WriteLine($"{name,-44} median {times[times.Count / 2],7:0.00} ms   p95 {times[(int)(times.Count * 0.95)],7:0.00} ms   max {times[^1],7:0.00} ms");
    }
}
