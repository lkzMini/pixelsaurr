using System.Diagnostics;
using SkiaSharp;

namespace Pixelsaurr.App.Services;

/// <summary>
/// Canvas frame times for benchmarks, written to stderr every 2 s when <c>PIXELSAURR_FRAME_PROBE=1</c>. Each frame waits
/// for the GPU to finish (synchronous flush), so the time is what the frame really costs, not just its recording.
/// Off by default: it costs nothing when disabled.
/// </summary>
public static class FrameProbe
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("PIXELSAURR_FRAME_PROBE") == "1";

    private static readonly List<double> Frames = [];
    private static Timer? _timer;

    public static long Start() => Enabled ? Stopwatch.GetTimestamp() : 0;

    public static void Stop(long start, GRRecordingContext? context, string canvas)
    {
        if (!Enabled)
        {
            return;
        }

        (context as GRContext)?.Flush(submit: true, synchronous: true);
        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        lock (Frames)
        {
            Frames.Add(ms);
        }

        _timer ??= new Timer(_ => Report(canvas), null, 2000, 2000);
    }

    private static void Report(string canvas)
    {
        double[] frames;
        lock (Frames)
        {
            frames = [.. Frames.Order()];
            Frames.Clear();
        }

        if (frames.Length > 0)
        {
            Console.Error.WriteLine($"[frames] {canvas}: {frames.Length} frames, median {frames[frames.Length / 2]:0.00} ms, p95 {frames[(int)(frames.Length * 0.95)]:0.00} ms, max {frames[^1]:0.00} ms");
        }
    }
}
