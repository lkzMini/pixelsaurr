using System.Diagnostics;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.Services;

/// <summary>
/// Memory breakdown for diagnostics, written to stderr every 2 s when <c>PIXELSAURR_MEMORY_PROBE=1</c>
/// (used by <c>tools/measure.sh --breakdown</c>). Off by default: it costs nothing when disabled.
/// </summary>
public static class MemoryProbe
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("PIXELSAURR_MEMORY_PROBE") == "1";

    private static long _gpuBytes;
    private static long _tileBytes;
    private static Timer? _timer;

    public static void Observe(GRRecordingContext? context, CompositeTileCache? cache)
    {
        if (!Enabled)
        {
            return;
        }

        if (context is GRContext gr)
        {
            gr.GetResourceCacheUsage(out _, out var bytes);
            _gpuBytes = bytes;
        }

        _tileBytes = cache?.CachedBytes ?? 0;
        _timer ??= new Timer(_ => Report(), null, 0, 2000);
    }

    private static void Report()
    {
        var info = GC.GetGCMemoryInfo();
        var loh = info.GenerationInfo.Length > 3 ? info.GenerationInfo[3].SizeAfterBytes : 0;
        using var process = Process.GetCurrentProcess();
        Console.Error.WriteLine(
            $"[memory] managed heap {Mb(info.HeapSizeBytes)} (LOH {Mb(loh)}, fragmented {Mb(info.FragmentedBytes)}, committed {Mb(info.TotalCommittedBytes)}) | " +
            $"display tiles {Mb(_tileBytes)} | GPU resource cache {Mb(_gpuBytes)} | private {Mb(process.PrivateMemorySize64)}");
    }

    private static string Mb(long bytes) => $"{bytes / (1024 * 1024)} MB";
}
