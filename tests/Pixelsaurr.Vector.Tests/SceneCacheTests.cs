using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector.Tests;

public sealed class SceneCacheTests : IDisposable
{
    private readonly SKSurface _direct = SKSurface.Create(new SKImageInfo(300, 200, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
    private readonly SKSurface _cached = SKSurface.Create(new SKImageInfo(300, 200, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
    private readonly SceneCache _cache = new();

    public void Dispose()
    {
        _cache.Release();
        _direct.Dispose();
        _cached.Dispose();
    }

    private static SKPicture Scene(int shapes, int seed = 1)
    {
        var random = new Random(seed);
        var document = VectorDocument.CreateBlank("Many", new Artboard("Many", 600, 400), "Layer");
        for (var i = 0; i < shapes; i++)
        {
            var color = new RgbaColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)(i % 3 == 0 ? 128 : 255));
            document.LayerAt(0).Children.Add(new VectorShape($"{i}", new EllipseGeometry(30, 20), new ShapeStyle(new SolidPaint(color), StrokeStyle.Solid(RgbaColor.Black, 1)))
            {
                Transform = Matrix2D.Rotation(i * 7) * Matrix2D.Translation(random.Next(600), random.Next(400)),
            });
        }

        return new SceneRenderer(document).Record(new Rect2(0, 0, 600, 400).Inflate(1000));
    }

    /// <summary>Paints one frame both ways, over the same page and with a scaled screen, and compares them.</summary>
    private bool Frame(SKPicture scene, float zoom, float x, float y)
    {
        var place = SKMatrix.CreateScaleTranslation(zoom, zoom, x, y);
        foreach (var surface in new[] { _direct, _cached })
        {
            var canvas = surface.Canvas;
            canvas.Save();
            canvas.Clear(SKColors.White);
            canvas.Scale(1.25f);
            if (surface == _cached)
            {
                _cache.Draw(canvas, null, scene, place);
            }
            else
            {
                canvas.Concat(place);
                canvas.DrawPicture(scene);
            }

            canvas.Restore();
        }

        using var expected = _direct.PeekPixels();
        using var actual = _cached.PeekPixels();
        // Skia smooths shapes cut by the edge of the screen in another way, so only what is further in is compared.
        var (a, b) = (expected.GetPixelSpan<byte>().ToArray(), actual.GetPixelSpan<byte>().ToArray());
        var different = Enumerable.Range(0, a.Length).Count(i =>
            i / 4 % 300 is > 30 and < 270 && i / 1200 is > 30 and < 170 && Math.Abs(a[i] - b[i]) > 4);
        Assert.InRange(different, 0, 60);
        return _cache.WasReused;
    }

    [Fact]
    public void Moving_around_and_dragging_copy_what_was_painted_and_look_the_same()
    {
        using var scene = Scene(600);

        Assert.False(Frame(scene, 0.8f, 0, 0));
        Assert.True(Frame(scene, 0.8f, 0, 0));
        Assert.True(Frame(scene, 0.8f, -16, -8));
        Assert.True(Frame(scene, 0.8f, -200, -120));
        Assert.True(Frame(scene, 0.8f, 40, 24));
        Frame(scene, 0.8f, 40.3f, 24.1f);
    }

    [Fact]
    public void A_change_or_another_zoom_is_painted_again()
    {
        using var scene = Scene(600);
        using var edited = Scene(600, seed: 2);
        Frame(scene, 1, 0, 0);
        Frame(scene, 1, 0, 0);

        Assert.False(Frame(edited, 1, 0, 0));
        Assert.True(Frame(edited, 1, 0, 0));
        Assert.False(Frame(edited, 2, 0, 0));
        _cache.Release();
        Assert.False(Frame(edited, 2, 0, 0));
    }

    [Fact]
    public void A_small_drawing_is_always_painted_directly()
    {
        using var scene = Scene(20);

        Assert.False(Frame(scene, 1, 0, 0));
        Assert.False(Frame(scene, 1, 0, 0));
    }
}
