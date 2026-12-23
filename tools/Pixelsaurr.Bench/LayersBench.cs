using System.Diagnostics;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;

/// <summary>Moving, scaling and turning layers of a 24 MP image with 20 of them: time and memory.</summary>
internal static class LayersBench
{
    private const int Width = 6000;
    private const int Height = 4000;
    private const int Count = 20;
    private const double Zoom = 0.2;

    public static void Run()
    {
        Memory("empty");
        var document = RasterDocument.CreateBlank("Bench", Width, Height, "Photo", (40, 90, 160, 255));
        var random = new Random(1);
        for (var i = 1; i < Count; i++)
        {
            // Half are as large as the photo and half are drawings of 6 MP.
            var area = i % 2 == 0 ? new PixelRect(0, 0, Width, Height) : new PixelRect(100 * i, 60 * i, 3000, 2000);
            var pixels = PixelBuffer.Empty(Width, Height);
            var data = new byte[area.Area * 4];
            random.NextBytes(data.AsSpan(0, 1 << 20));
            for (var p = 3; p < data.Length; p += 4)
            {
                data[p] = 255;
            }

            PixelCopy.Write(pixels, area, data);
            pixels.MarkPainted(area);
            document.Add(new RasterLayer($"Layer {i}", pixels) { Opacity = 0.7 });
        }

        Memory($"{Count} layers of 24 MP");
        Time("the box of all of them, the first time", () => _ = document.Layers.Select(l => LayerTransform.BoxOf(l)).ToList());

        Drag("a 6 MP drawing", document, 19);
        Drag("a layer as large as the photo", document, 18);
        foreach (var index in new[] { 19, 18 })
        {
            var layer = document.Layers[index];
            var name = index == 19 ? "6 MP drawing" : "24 MP layer";
            var center = LayerTransform.BoxOf(layer)!.Value.Center;
            var small = Time($"{name}: to half", () => LayerTransform.Apply(layer, Matrix2D.Scale(0.5, 0.5, center), true, default));
            Memory("after it");
            var back = Time($"{name}: back to its size", () => LayerTransform.Apply(small, Matrix2D.Scale(2, 2, center), true, default));
            Console.WriteLine($"{name}: the same as before: {back.Pixels.Pixels.AsSpan().SequenceEqual(layer.Pixels.Pixels)}");
            Time($"{name}: turned 10 degrees", () => LayerTransform.Apply(layer, Matrix2D.Rotation(10, center), true, default));
        }

        Memory("at the end");
    }

    /// <summary>The time from a new place to its picture while it is dragged.</summary>
    private static void Drag(string name, RasterDocument document, int index)
    {
        const int Frames = 60;
        using var live = new LiveView();
        var states = LayerState.Of(document.Tree);
        var times = new List<double>();
        for (var i = 0; i < Frames; i++)
        {
            var matrix = LayerTransform.ToSkia(Matrix2D.Rotation(i / 4.0) * Matrix2D.Scale(1 - (i / 200.0), 1 - (i / 200.0)) * Matrix2D.Translation(i * 5, i * 3));
            LayerState[] moved = [.. states.Select((s, n) => n == index ? s with { Transform = matrix } : s)];
            var clock = Stopwatch.StartNew();
            live.Show(moved, Width, Height, new PixelRect(0, 0, Width, Height), Zoom);
            live.WhenIdleAsync().GetAwaiter().GetResult();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        Console.WriteLine($"dragging {name}: first {times[0]:0} ms, then median {times.Skip(1).Order().ElementAt(Frames / 2):0.0} ms, worst {times.Skip(1).Max():0.0} ms");
        Memory("with the view of the drag");
    }

    private static T Time<T>(string name, Func<T> run)
    {
        var clock = Stopwatch.StartNew();
        var result = run();
        Console.WriteLine($"{name}: {clock.Elapsed.TotalMilliseconds:0} ms");
        return result;
    }

    private static void Time(string name, Action run) => Time(name, () =>
    {
        run();
        return 0;
    });

    private static void Memory(string when)
    {
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"  memory, {when}: {process.WorkingSet64 >> 20} MB in RAM, {process.PrivateMemorySize64 >> 20} MB reserved");
    }
}
