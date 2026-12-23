using Pixelsaurr.Core.Documents;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

/// <summary>With the real model, which tools/fetch-model.* brings.</summary>
public class SubjectFinderTests
{
    private static readonly string Model = Path.Combine(AppContext.BaseDirectory, "models", "birefnet-lite.onnx");

    /// <summary>What this computer has free at the moment is not what is being tested.</summary>
    private static long Plenty() => 8L << 30;

    /// <summary>A red ball with some light on it over a wall and a floor, or only transparent around it.</summary>
    private static PixelBuffer Ball(bool isCutOut = false)
    {
        var pixels = new PixelBuffer(600, 400);
        using var pinned = new PinnedPixels(pixels);
        using var surface = pinned.CreateSurface();
        using var paint = new SKPaint { IsAntialias = true };
        if (!isCutOut)
        {
            surface.Canvas.Clear(new SKColor(196, 204, 210));
            paint.Color = new SKColor(150, 120, 96);
            surface.Canvas.DrawRect(0, 280, 600, 120, paint);
        }

        paint.Shader = SKShader.CreateRadialGradient(new SKPoint(270, 160), 160, [new SKColor(255, 150, 130), new SKColor(200, 30, 30), new SKColor(90, 8, 12)], SKShaderTileMode.Clamp);
        surface.Canvas.DrawCircle(300, 200, 110, paint);
        surface.Flush();
        return pixels;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_model_tells_the_subject_from_the_background(bool isCutOut)
    {
        var progress = new Steps();
        var subject = new SubjectFinder(Model, Plenty).Find(Ball(isCutOut), progress, TestContext.Current.CancellationToken);
        Assert.Equal(600 * 400, subject.Length);
        foreach (var (x, y) in new[] { (300, 200), (300, 110), (210, 200), (390, 200) })
        {
            Assert.InRange(subject[(y * 600) + x], 240, 255);
        }

        foreach (var (x, y) in new[] { (5, 5), (590, 5), (100, 200), (520, 200) })
        {
            Assert.InRange(subject[(y * 600) + x], 0, 15);
        }

        Assert.NotEmpty(progress.Values);
        Assert.All(progress.Values, v => Assert.InRange(v, 0, 1));
    }

    [Theory]
    [InlineData(50)]
    [InlineData(7000)]
    public void It_can_be_cancelled_at_any_time(int milliseconds)
    {
        using var cancel = new CancellationTokenSource(milliseconds);
        try
        {
            new SubjectFinder(Model, Plenty).Find(Ball(), null, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // Only a fast computer ends before the longer one.
        Assert.NotEqual(50, milliseconds);
    }

    [Fact]
    public void It_says_why_it_cannot_be_done()
    {
        var token = TestContext.Current.CancellationToken;
        var missing = Assert.Throws<SubjectException>(() => new SubjectFinder(Path.Combine(AppContext.BaseDirectory, "none.onnx")).Find(Ball(), null, token));
        Assert.Equal(SubjectProblem.Missing, missing.Problem);
        var little = Assert.Throws<SubjectException>(() => new SubjectFinder(Model, () => 1L << 30).Find(Ball(), null, token));
        Assert.Equal(SubjectProblem.LittleMemory, little.Problem);

        var damaged = Path.GetTempFileName();
        try
        {
            File.WriteAllText(damaged, "not a model");
            var failed = Assert.Throws<SubjectException>(() => new SubjectFinder(damaged, Plenty).Find(Ball(), null, token));
            Assert.Equal(SubjectProblem.Failed, failed.Problem);
        }
        finally
        {
            File.Delete(damaged);
        }
    }

    [Fact]
    public void The_available_memory_is_read_from_the_system()
    {
        Assert.InRange(SystemMemory.Available(), 1L << 24, 1L << 44);
        Assert.Equal(8123456L * 1024, SystemMemory.FromMeminfo("    8123456 kB"));
        Assert.Equal(long.MaxValue, SystemMemory.FromMeminfo("?"));
    }

    [Fact]
    public void The_expected_progress_never_reaches_the_end_by_itself()
    {
        Assert.Equal(0.5, SubjectFinder.Expected(0.5), 3);
        Assert.InRange(SubjectFinder.Expected(1), 0.8, 0.95);
        Assert.InRange(SubjectFinder.Expected(3), 0.95, 1);
        Assert.True(SubjectFinder.Expected(0.79) < SubjectFinder.Expected(0.81));
    }

    private sealed class Steps : IProgress<double>
    {
        public System.Collections.Concurrent.ConcurrentBag<double> Values { get; } = [];

        public void Report(double value) => Values.Add(value);
    }
}
