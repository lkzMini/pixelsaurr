using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

/// <summary>What is seen while something is dragged is the same as what is calculated, and all of it at once.</summary>
public class LiveViewTests
{
    private const int Width = 1200;
    private const int Height = 800;
    private static readonly PixelBuffer Below = Plain(40, 80, 120, 255);
    private static readonly PixelBuffer Above = Plain(240, 200, 20, 255);

    public static TheoryData<string, double> Cases
    {
        get
        {
            var cases = new TheoryData<string, double>();
            foreach (var kind in new[] { "plain", "mask", "effects", "folder", "multiply" })
            {
                cases.Add(kind, 1);
                cases.Add(kind, 0.5);
                cases.Add(kind, 0.2);
            }

            return cases;
        }
    }

    private static PixelBuffer Plain(byte r, byte g, byte b, byte a)
    {
        var pixels = new PixelBuffer(Width, Height);
        pixels.Fill(b, g, r, a);
        return pixels;
    }

    private static LayerState[] Layers(string kind, double opacity)
    {
        var photo = new LayerState(Below, true, 1, BlendMode.Normal);
        var drawing = new LayerState(Above, true, opacity, BlendMode.Normal);
        return kind switch
        {
            "mask" => [photo, drawing with { Mask = LayerMask.Filled(Width, Height, 128) }],
            "effects" => [photo, drawing with { Pixels = Square(), Effects = new LayerEffects(new ShadowEffect(RgbaColor.Black, 0.6, 20, 20, 24), new OutlineEffect(RgbaColor.White, 16)) }],
            "folder" => [photo, new FolderState([drawing with { Opacity = 1 }, new LayerState(Square(), true, 0.5, BlendMode.Multiply)], true, opacity, BlendMode.Normal)],
            "multiply" => [photo, drawing with { BlendMode = BlendMode.Multiply }],
            _ => [photo, drawing],
        };
    }

    private static PixelBuffer Square()
    {
        var pixels = PixelBuffer.Empty(Width, Height);
        var rect = new PixelRect(400, 200, 400, 400);
        PixelCopy.Write(pixels, rect, Enumerable.Repeat((byte)255, 400 * 400 * 4).ToArray());
        pixels.MarkPainted(rect);
        return pixels;
    }

    private static SKColor[] Seen(LiveView live)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            Assert.True(live.Draw(canvas, new SKSamplingOptions(SKFilterMode.Linear)));
        }

        return bitmap.Pixels;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Every_opacity_is_seen_as_calculated(string kind, double zoom)
    {
        using var live = new LiveView();
        foreach (var opacity in new[] { 0, 0.25, 0.5, 0.75, 1 })
        {
            var layers = Layers(kind, opacity);
            live.Show(layers, Width, Height, new PixelRect(0, 0, Width, Height), zoom);
            await live.WhenIdleAsync();

            var seen = Seen(live);
            var right = Compositor.Flatten(layers, Width, Height);
            foreach (var (x, y) in new[] { (100, 100), (600, 400), (440, 240), (1100, 700) })
            {
                var i = ((y * Width) + x) * 4;
                var color = seen[(y * Width) + x];
                Assert.InRange(color.Red, right.Pixels[i + 2] - 1, right.Pixels[i + 2] + 1);
                Assert.InRange(color.Green, right.Pixels[i + 1] - 1, right.Pixels[i + 1] + 1);
                Assert.InRange(color.Blue, right.Pixels[i] - 1, right.Pixels[i] + 1);
            }
        }
    }

    [Fact]
    public async Task Dragging_never_shows_two_values_together_nor_goes_back()
    {
        using var live = new LiveView();
        var last = -1;
        for (var step = 0; step <= 60; step++)
        {
            live.Show(Layers("plain", step / 60.0), Width, Height, new PixelRect(0, 0, Width, Height), 0.5);
            await Task.Delay(5, TestContext.Current.CancellationToken);
            using var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            {
                if (!live.Draw(canvas, SKSamplingOptions.Default))
                {
                    continue;
                }
            }

            // Making it larger to draw it can round one level up or down.
            var values = bitmap.Pixels.Select(p => (int)p.Red).Distinct().ToList();
            Assert.InRange(values.Max() - values.Min(), 0, 1);
            Assert.True(values.Max() >= last);
            last = values.Min();
        }

        await live.WhenIdleAsync();
        Assert.All(Seen(live), p => Assert.Equal(240, p.Red));
    }

    [Fact]
    public async Task What_does_not_change_is_joined_without_changing_the_picture()
    {
        using var live = new LiveView();
        LayerState shade = new(Plain(200, 120, 90, 255), true, 0.4, BlendMode.Multiply), veil = new(Plain(10, 220, 30, 255), true, 0.2, BlendMode.Normal);
        for (var i = 0; i <= 20; i++)
        {
            LayerState[] layers =
            [
                new(Below, true, 1, BlendMode.Normal), shade, new FolderState([veil], true, 0.5, BlendMode.Normal),
                new(Above, true, i / 20.0, i > 10 ? BlendMode.Screen : BlendMode.Normal), veil, i % 5 == 0 ? shade : veil, veil,
            ];
            live.Show(layers, Width, Height, new PixelRect(0, 0, Width, Height), 0.5);
            await live.WhenIdleAsync();
            var (seen, right) = (Seen(live)[0], Compositor.Flatten(layers, Width, Height).Pixels);
            Assert.InRange(seen.Red, right[2] - 2, right[2] + 2);
            Assert.InRange(seen.Green, right[1] - 2, right[1] + 2);
            Assert.InRange(seen.Blue, right[0] - 2, right[0] + 2);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0.25)]
    public async Task Something_turned_or_made_larger_is_seen_in_its_place(double zoom)
    {
        using var live = new LiveView();
        var square = new LayerState(Square(), true, 1, BlendMode.Normal, Mask: LayerMask.Filled(Width, Height, 255)) { Transform = SKMatrix.CreateScale(0.5f, 0.5f, 400, 200) };
        live.Show([square], Width, Height, new PixelRect(0, 0, Width, Height), zoom);
        await live.WhenIdleAsync();
        var seen = Seen(live);

        Assert.Equal(255, seen[(390 * Width) + 590].Alpha);
        Assert.Equal(0, seen[(410 * Width) + 610].Alpha);
        Assert.Equal(0, seen[(190 * Width) + 390].Alpha);
    }

    [Fact]
    public async Task What_was_painted_since_is_seen()
    {
        var document = RasterDocument.CreateBlank("Test", Width, Height, "Background", (0, 0, 0, 255));
        using var live = new LiveView();
        for (var value = 0; value < 2; value++)
        {
            document.Layers[0].Pixels.Pixels.AsSpan().Fill((byte)(value * 255));
            document.NotifyPixelsChanged(document.Layers[0], document.Grid.Bounds);
            live.Show(LayerState.Of(document.Tree), Width, Height, document.Grid.Bounds, 0.5);
            await live.WhenIdleAsync();
            Assert.Equal(value * 255, Seen(live)[0].Red);
        }
    }
}
