using System.Diagnostics;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

// Timings on a 24 MP photo (docs/PROGRESS.md, "Metrics per phase").
// Usage: dotnet run -c Release --project tools/Pixelsaurr.Bench -- [photo.jpg]
//        dotnet run -c Release --project tools/Pixelsaurr.Bench -- --three-layers out.pixelsaurr [photo.jpg]
//        (writes the 24 MP, 3-layer project used for the "24 MP and 3 layers" memory row)
//        dotnet run -c Release --project tools/Pixelsaurr.Bench -- --only wand
//        dotnet run -c Release --project tools/Pixelsaurr.Bench -- --vector [scene.pixelsaurr]
//        dotnet run -c Release --project tools/Pixelsaurr.Bench -- --playback video.mp4 [seconds]
//        dotnet run -c Release --project tools/Pixelsaurr.Bench -- --export video.mp4 [seconds]
//        (2000-object illustration: record, zoom/pan frames, click/marquee selection and drag; optionally saves it)
if (args is ["--playback", var video, ..])
{
    PlaybackBench.Run(video, args.Length > 2 ? int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 10);
    return;
}

if (args is ["--export", var source, ..])
{
    await ExportBench.RunAsync(source, args.Length > 2 ? int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 20);
    return;
}

if (args is ["--vector", ..])
{
    await VectorBench.RunAsync(args.Length > 1 ? args[1] : null);
    return;
}

if (args is ["--layers"])
{
    LayersBench.Run();
    return;
}

if (args is ["--opacity"])
{
    OpacityBench.Run();
    return;
}

if (args is ["--three-layers", var output, ..])
{
    var photo = ImageImporter.Import(args.Length > 2 ? args[2] : CreateSample()).ToDocument("three layers", "Background");
    var copy = photo.Layers[0].Another("Copy", photo.Layers[0].Pixels.Clone(), [], null);
    copy.BlendMode = BlendMode.Multiply;
    copy.Opacity = 0.6;
    var paint = new PixelBuffer(photo.Width, photo.Height);
    PixelCopy.Write(paint, new PixelRect(500, 500, 2000, 1000), Enumerable.Repeat((byte)200, 2000 * 1000 * 4).ToArray());
    photo.Add(copy);
    photo.Add(new RasterLayer("Paint", paint));
    await new Pixelsaurr.Core.Projects.ProjectSerializer(new SkiaRasterCodec(), "bench")
        .SaveAsync(Pixelsaurr.Core.Projects.ProjectSerializer.CreateSnapshot(photo), output);
    Console.WriteLine($"Wrote {output}");
    return;
}

// "--only wand" measures the image operations with that word in their name.
var only = args is ["--only", var word] ? word : null;
var path = args.Length > 0 && only is null ? args[0] : CreateSample();
Console.WriteLine($"Image: {path}");

Measure("open (decode to layer)", 3, () => _ = ImageImporter.Import(path));
var result = ImageImporter.Import(path);
var document = result.ToDocument("bench", "Background");
Console.WriteLine($"Size: {document.Width} × {document.Height} ({document.Width * (long)document.Height / 1_000_000.0:0.0} MP)");

Measure("composite all tiles (display cache)", 3, () =>
{
    using var cache = new CompositeTileCache();
    cache.SetLayers(LayerState.Of(document.Tree), document.Width, document.Height);
    cache.WhenIdleAsync().GetAwaiter().GetResult();
});

MeasureTimed("recomposite one brush dab (64 px)", 20, () =>
{
    using var cache = new CompositeTileCache();
    cache.SetLayers(LayerState.Of(document.Tree), document.Width, document.Height);
    cache.WhenIdleAsync().GetAwaiter().GetResult();
    var sw = Stopwatch.StartNew();
    cache.Invalidate(new PixelRect(3000, 2000, 64, 64));
    cache.WhenIdleAsync().GetAwaiter().GetResult();
    return sw.Elapsed.TotalMilliseconds;
});

MeasureTimed("brush segment, 64 px, paint + recomposite", 1, () =>
{
    using var cache = new CompositeTileCache();
    cache.SetLayers(LayerState.Of(document.Tree), document.Width, document.Height);
    cache.WhenIdleAsync().GetAwaiter().GetResult();
    var recorder = new PixelEditRecorder(document, document.Layers[0]);
    using var stroke = new PaintStroke(recorder, null, SKColors.Red, 1, erase: false);
    var times = new List<double>();
    for (var i = 0; i < 200; i++)
    {
        var sw = Stopwatch.StartNew();
        var rect = stroke.LineTo(500 + (i * 20), 1500 + (Math.Sin(i / 10.0) * 400), 64, 0.8);
        cache.Invalidate(rect);
        cache.WhenIdleAsync().GetAwaiter().GetResult();
        times.Add(sw.Elapsed.TotalMilliseconds);
    }

    times.Sort();
    Console.WriteLine($"  per pointer move (20 px apart): median {times[times.Count / 2]:0.00} ms, p95 {times[(int)(times.Count * 0.95)]:0.00} ms, max {times[^1]:0.00} ms");
    return times[times.Count / 2];
});
MeasureTimed("brush segment, 300 px soft", 1, () =>
{
    var recorder = new PixelEditRecorder(document, document.Layers[0]);
    using var stroke = new PaintStroke(recorder, null, SKColors.Blue, 0.5, erase: false);
    var times = new List<double>();
    for (var i = 0; i < 60; i++)
    {
        var sw = Stopwatch.StartNew();
        stroke.LineTo(500 + (i * 60), 2500, 300, 0);
        times.Add(sw.Elapsed.TotalMilliseconds);
    }

    times.Sort();
    return times[times.Count / 2];
});

var full = new PixelRect(0, 0, document.Width, document.Height);
var before = new PixelBuffer(document.Width, document.Height, PixelCopy.Read(document.Layers[0].Pixels, full));
foreach (var (kind, values) in new (AdjustmentKind, double[])[]
{
    (AdjustmentKind.Improve, [70, .. PhotoMeasure.Of(before).ToValues()]), (AdjustmentKind.Temperature, [30, 0]), (AdjustmentKind.ShadowsHighlights, [50, -50]),
    (AdjustmentKind.Vignette, [50, 50]), (AdjustmentKind.BrightnessContrast, [20, 20]), (AdjustmentKind.HueSaturation, [30, 20, 0]), (AdjustmentKind.Levels, [10, 240, 1.2, 0, 255]),
    (AdjustmentKind.GaussianBlur, [8]), (AdjustmentKind.Sharpen, [100, 1.5]),
})
{
    Measure($"adjust {kind} (whole 24 MP layer)", 3, () => Adjustments.Apply(kind, values, before, document.Layers[0].Pixels, full, null));
}

foreach (var size in new[] { 40, 200, 600 })
{
    Measure($"heal a spot of {size} px", 3, () => SpotHealer.Heal(new PixelEditRecorder(document, document.Layers[0]), [new SKPoint(3000, 2000)], size, null));
}

Measure("composite a layer that hides something", 3, () =>
{
    document.Layers[0].Mask = LayerMask.Filled(document.Width, document.Height, 128);
    using var hiding = new CompositeTileCache();
    hiding.SetLayers([LayerState.Of(document.Layers[0])], document.Width, document.Height);
    hiding.SetVisible(document.Grid.Bounds);
    hiding.WhenIdleAsync().GetAwaiter().GetResult();
    document.Layers[0].Mask = null;
});

var text = new RasterLayer("text", new PixelBuffer(document.Width, document.Height)) { Effects = new LayerEffects(new ShadowEffect(RgbaColor.Black, 0.6, 20, 20, 40), new OutlineEffect(RgbaColor.White, 16)) };
for (var row = 1000; row < 1600; row++)
{
    text.Pixels.Pixels.AsSpan(((row * document.Width) + 1000) * 4, 3000 * 4).Fill(255);
}

Measure("composite a text with shadow and outline", 3, () =>
{
    using var cache = new CompositeTileCache();
    cache.SetLayers([LayerState.Of(document.Layers[0]), LayerState.Of(text)], document.Width, document.Height);
    cache.WhenIdleAsync().GetAwaiter().GetResult();
});

Measure("magic wand, everywhere", 3, () => _ = ColorSelection.Similar(document.Layers[0].Pixels, 3000, 2000, 32, contiguous: false));
Measure("magic wand, connected", 3, () => _ = ColorSelection.Similar(document.Layers[0].Pixels, 3000, 2000, 48, contiguous: true));
var chosen = ColorSelection.Similar(document.Layers[0].Pixels, 3000, 2000, 32, contiguous: false)!;
Measure("mark the background, first time", 3, () => _ = BackgroundMap.Of(document.Layers[0].Pixels));
var map = BackgroundMap.Of(document.Layers[0].Pixels);
var byHand = BackgroundCorrections.With(null, chosen, SelectionMode.Subtract);
var step = BackgroundMark.PreviewStep(document.Width, document.Height);
Measure("mark the background, a click", 3, () => _ = BackgroundMap.Around(document.Layers[0].Pixels, 3000, 2000, 30));
Measure("mark the background, while a slider moves", 9, () => _ = BackgroundMark.Build(document.Width, document.Height, map, null, byHand, new BackgroundMarkSettings(BackgroundMethod.Color, 30, true, 1, 0), step));
Measure("mark the background, slider let go", 3, () => _ = BackgroundMark.Build(document.Width, document.Height, map, null, byHand, new BackgroundMarkSettings(BackgroundMethod.Color, 30, true, 1, 0)));
Measure("mark the background, let go, soft edge", 3, () => _ = BackgroundMark.Build(document.Width, document.Height, map, null, byHand, new BackgroundMarkSettings(BackgroundMethod.Color, 30, true, 1, 12)));
byte[] subject = [];
var (portrait, changed) = (new PixelBuffer(document.Width, document.Height), new PixelBuffer(document.Width, document.Height));
using (var pinned = new PinnedPixels(portrait))
using (var surface = pinned.CreateSurface())
using (var paint = new SKPaint { IsAntialias = true, Color = new SKColor(200, 30, 30) })
{
    surface.Canvas.Clear(new SKColor(200, 206, 212));
    surface.Canvas.DrawCircle(document.Width / 2, document.Height / 2, document.Height / 4, paint);
    surface.Flush();
}

Measure("subject: find it with the model", 1, () => subject = new SubjectFinder(SubjectFinder.BundledModel, () => long.MaxValue).Find(portrait, null, CancellationToken.None));
if (subject.Length > 0)
{
    var settings = new BackgroundMarkSettings(BackgroundMethod.Subject, 0, true, 0, 0);
    RasterSelection behind = null!;
    Measure("subject: mark the rest", 3, () => behind = BackgroundMark.Build(document.Width, document.Height, null, subject, null, settings)!);
    foreach (var kind in new[] { AdjustmentKind.BlurBackground, AdjustmentKind.BrightenSubject })
    {
        Measure("subject: " + kind, 5, () => Adjustments.Apply(kind, [35], portrait, changed, new PixelRect(0, 0, document.Width, document.Height), behind));
    }
}

Measure("soften a selection, 20 px", 3, () => _ = Selections.Soften(chosen, 20));
Measure("invert a selection", 3, () => _ = Selections.Invert(chosen, document.Width, document.Height));

Measure("keep the before: what opening waits for", 3, () => _ = new BeforePicture(document));
Measure("see the before: compress and open", 3, () => new BeforePicture(document).OpenAsync().GetAwaiter().GetResult()?.Dispose());
Measure("straighten 3°", 3, () => _ = Straightening.Apply(document.Layers[0], 3));
Measure("rotate 90°", 3, () => _ = RasterTransforms.Rotate(document.Layers[0].Pixels, RotateAngle.Clockwise90));
Measure("resize to 50 % (Lanczos)", 2, () => _ = RasterTransforms.Resize(document.Layers[0].Pixels, document.Width / 2, document.Height / 2, ResampleMethod.Lanczos));
Measure("export JPEG q90", 2, () => ImageExporter.Export(document.Layers[0].Pixels, null, Path.Combine(Path.GetTempPath(), "pixelsaurr-bench.jpg"), new ExportOptions(ExportFormat.Jpeg)));
File.Delete(Path.Combine(Path.GetTempPath(), "pixelsaurr-bench.jpg"));

void Measure(string name, int runs, Action action) => MeasureTimed(name, runs, () =>
{
    var sw = Stopwatch.StartNew();
    action();
    return sw.Elapsed.TotalMilliseconds;
});

void MeasureTimed(string name, int runs, Func<double> run)
{
    if (only is not null && !name.Contains(only, StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    var times = Enumerable.Range(0, runs).Select(_ => run()).Order().ToList();
    var extra = PeakMemory(() => run());
    Console.WriteLine($"{name,-42} median {times[times.Count / 2],8:0.0} ms   (min {times[0]:0.0}, max {times[^1]:0.0})   peak +{extra / 1048576.0:0} MB");
}

// The most private memory the process takes above what it had before, looked at every few milliseconds.
static long PeakMemory(Action run)
{
    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    using var process = Process.GetCurrentProcess();
    var start = process.PrivateMemorySize64;
    var peak = start;
    var done = false;
    var watcher = new Thread(() =>
    {
        while (!Volatile.Read(ref done))
        {
            process.Refresh();
            peak = Math.Max(peak, process.PrivateMemorySize64);
            Thread.Sleep(2);
        }
    });
    watcher.Start();
    run();
    Volatile.Write(ref done, true);
    watcher.Join();
    return peak - start;
}

static string CreateSample()
{
    var file = Path.Combine(Path.GetTempPath(), "pixelsaurr-bench-24mp.jpg");
    if (File.Exists(file))
    {
        return file;
    }

    using var bitmap = new SKBitmap(6000, 4000);
    using (var canvas = new SKCanvas(bitmap))
    using (var gradient = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(6000, 4000), [SKColors.Red, SKColors.Blue, SKColors.Yellow], SKShaderTileMode.Clamp) })
    using (var noise = new SKPaint { Shader = SKShader.CreatePerlinNoiseFractalNoise(0.05f, 0.05f, 4, 1), BlendMode = SKBlendMode.Overlay })
    {
        canvas.DrawRect(0, 0, 6000, 4000, gradient);
        canvas.DrawRect(0, 0, 6000, 4000, noise);
    }

    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Jpeg, 92);
    File.WriteAllBytes(file, data.ToArray());
    return file;
}
