using System.Diagnostics;
using Lienzo.Core.Documents;
using Lienzo.Core.Raster;
using Lienzo.Imaging;
using SkiaSharp;

// Timings on a 24 MP photo (docs/PROGRESS.md, "Métricas por fase").
// Usage: dotnet run -c Release --project tools/Lienzo.Bench -- [photo.jpg]
var path = args.Length > 0 ? args[0] : CreateSample();
Console.WriteLine($"Image: {path}");

Measure("open (decode to layer)", 3, () => _ = ImageImporter.Import(path));
var result = ImageImporter.Import(path);
var document = result.ToDocument("bench", "Fondo");
Console.WriteLine($"Size: {document.Width} × {document.Height} ({document.Width * (long)document.Height / 1_000_000.0:0.0} MP)");

Measure("composite all tiles (display cache)", 3, () =>
{
    using var cache = new CompositeTileCache();
    cache.SetLayers(document.Layers.Select(LayerState.Of).ToArray(), document.Width, document.Height);
    cache.WhenIdleAsync().GetAwaiter().GetResult();
});

MeasureTimed("recomposite one brush dab (64 px)", 20, () =>
{
    using var cache = new CompositeTileCache();
    cache.SetLayers(document.Layers.Select(LayerState.Of).ToArray(), document.Width, document.Height);
    cache.WhenIdleAsync().GetAwaiter().GetResult();
    var sw = Stopwatch.StartNew();
    cache.Invalidate(new PixelRect(3000, 2000, 64, 64));
    cache.WhenIdleAsync().GetAwaiter().GetResult();
    return sw.Elapsed.TotalMilliseconds;
});

Measure("rotate 90°", 3, () => _ = RasterTransforms.Rotate(document.Layers[0].Pixels, RotateAngle.Clockwise90));
Measure("resize to 50 % (Lanczos)", 2, () => _ = RasterTransforms.Resize(document.Layers[0].Pixels, document.Width / 2, document.Height / 2, ResampleMethod.Lanczos));
Measure("export JPEG q90", 2, () => ImageExporter.Export(document.Layers[0].Pixels, null, Path.Combine(Path.GetTempPath(), "lienzo-bench.jpg"), new ExportOptions(ExportFormat.Jpeg)));
File.Delete(Path.Combine(Path.GetTempPath(), "lienzo-bench.jpg"));

static void Measure(string name, int runs, Action action) => MeasureTimed(name, runs, () =>
{
    var sw = Stopwatch.StartNew();
    action();
    return sw.Elapsed.TotalMilliseconds;
});

static void MeasureTimed(string name, int runs, Func<double> run)
{
    var times = Enumerable.Range(0, runs).Select(_ => run()).Order().ToList();
    Console.WriteLine($"{name,-38} median {times[times.Count / 2],8:0.0} ms   (min {times[0]:0.0}, max {times[^1]:0.0})");
}

static string CreateSample()
{
    var file = Path.Combine(Path.GetTempPath(), "lienzo-bench-24mp.jpg");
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
