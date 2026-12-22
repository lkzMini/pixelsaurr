using System.Diagnostics;
using System.Globalization;

namespace Lienzo.Media.Export;

/// <summary>A way of compressing the picture: the FFmpeg encoder with the options around it.</summary>
/// <param name="Setup">Options that go before the inputs (the graphics card to use).</param>
/// <param name="Upload">End of the filter chain: the layout of the picture the encoder takes.</param>
internal sealed record VideoEncoder(
    string Name, bool IsHardware, string Upload, Func<ExportSettings, IEnumerable<string>> Options, params string[] Setup);

/// <summary>The encoders the app knows, best first, and which of them this ffmpeg and this computer have.</summary>
internal static class VideoEncoders
{
    private const string Software = "format=yuv420p";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(20);

    private static readonly VideoEncoder X264 = new("libx264", false, Software, s =>
        ["-preset", "veryfast", "-profile:v", "high", .. s.VideoKilobits is { } rate ? Limited(rate) : ["-crf", Pick(s, 18, 21, 26)]]);

    private static readonly VideoEncoder Vp9 = new("libvpx-vp9", false, Software, s =>
        // "realtime" is a way of working, not a promise: many times faster than "good" for files a sixth larger.
        ["-deadline", "realtime", "-cpu-used", s.Quality == ExportQuality.Best ? "5" : "7", "-row-mt", "1", "-tile-columns", "2", "-threads", "8", .. s.VideoKilobits is { } rate ? Limited(rate) : ["-crf", Pick(s, 27, 32, 38), "-b:v", "0"]]);

    private static readonly VideoEncoder Amf = new("h264_amf", true, "format=nv12", s =>
        ["-usage", "transcoding", "-quality", "quality", "-profile:v", "high", .. s.VideoKilobits is { } rate
            ? ["-rc", "vbr_peak", .. Limited(rate)]
            : (string[])["-rc", "cqp", "-qp_i", Pick(s, 18, 21, 26), "-qp_p", Pick(s, 20, 23, 28), "-qp_b", Pick(s, 22, 25, 30)]]);

    /// <summary>Encoders without a constant quality: they are given the bit rate that quality usually takes.</summary>
    private static readonly VideoEncoder[] ByBitrate =
    [
        new("libopenh264", false, Software, s => Limited(s.VideoKilobits ?? UsualKilobits(s))),
        new("h264_mf", false, "format=nv12", s => Limited(s.VideoKilobits ?? UsualKilobits(s))),
    ];

    /// <summary>Those that may work for these settings, in the order to try them. The software ones close the list.</summary>
    public static IReadOnlyList<VideoEncoder> For(ExportSettings settings)
    {
        if (settings.Format == ExportFormat.WebM)
        {
            return [Vp9];
        }

        IEnumerable<VideoEncoder> hardware = !settings.UseHardware ? []
            : OperatingSystem.IsWindows() ? [Amf]
            : GraphicsCards().Select(Vaapi);
        return [.. hardware, X264, .. ByBitrate];
    }

    /// <summary>Says what the colours that arrive are (see <see cref="FFmpeg.VideoColors"/>) and lays them out for the encoder.</summary>
    private static string Filter(VideoEncoder encoder) =>
        "setparams=range=tv:colorspace=bt709:color_primaries=bt709:color_trc=bt709," + encoder.Upload;

    public static IEnumerable<string> Arguments(VideoEncoder encoder, ExportSettings settings) =>
    [
        "-vf", Filter(encoder), "-c:v", encoder.Name, .. encoder.Options(settings),
        "-g", ((int)Math.Max(1, Math.Round(settings.Rate.Value * 2))).ToString(CultureInfo.InvariantCulture),
        "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
    ];

    /// <summary>Compresses a few pictures of the real size to see whether it works here: being in the list only means it was compiled in.</summary>
    public static async Task<bool> WorksAsync(string ffmpeg, VideoEncoder encoder, ExportSettings settings, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TestTimeout);
        try
        {
            await using var process = new EncoderProcess(ffmpeg,
            [
                .. encoder.Setup, "-f", "lavfi", "-i",
                string.Create(CultureInfo.InvariantCulture, $"color=c=gray:size={settings.Width}x{settings.Height}:rate={settings.Rate.Numerator}/{settings.Rate.Denominator},format=yuv420p"),
                "-frames:v", "10", .. Arguments(encoder, settings), "-f", "null", "-",
            ]);
            await process.FinishAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (ExportException ex) when (ex.Error != ExportError.FfmpegMissing)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Names of the encoders this ffmpeg was built with.</summary>
    public static async Task<IReadOnlySet<string>> AvailableAsync(string ffmpeg, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(ffmpeg, ["-hide_banner", "-loglevel", "error", "-encoders"])
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TestTimeout);
        Process? process = null;
        try
        {
            process = Process.Start(start);
            var text = process is null ? string.Empty : await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);

            // " V....D libx264    libx264 H.264 …", after a legend that ends in a line of dashes.
            var names = text.Split('\n')
                .SkipWhile(l => !l.Contains("------", StringComparison.Ordinal)).Skip(1)
                .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length > 1).Select(p => p[1])
                .ToHashSet(StringComparer.Ordinal);
            return names.Count > 0 ? names : throw new ExportException(ExportError.FfmpegMissing, $"{ffmpeg} lists no encoders");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ExportException(ExportError.FfmpegMissing, $"{ffmpeg}: {ex.Message}", ex);
        }
        finally
        {
            if (process is { HasExited: false })
            {
                process.Kill(entireProcessTree: true);
            }

            process?.Dispose();
        }
    }

    private static VideoEncoder Vaapi(string card) => new(
        "h264_vaapi", true, "format=nv12,hwupload", s =>
            ["-profile:v", "high", .. s.VideoKilobits is { } rate ? ["-rc_mode", "VBR", .. Limited(rate)] : (string[])["-rc_mode", "CQP", "-qp", Pick(s, 19, 22, 27)]],
        "-vaapi_device", card);

    private static IEnumerable<string> GraphicsCards() =>
        Directory.Exists("/dev/dri") ? Directory.EnumerateFiles("/dev/dri", "renderD*").Order(StringComparer.Ordinal) : [];

    private static string Pick(ExportSettings settings, int best, int good, int small) =>
        (settings.Quality switch { ExportQuality.Best => best, ExportQuality.Good => good, _ => small }).ToString(CultureInfo.InvariantCulture);

    private static string[] Limited(int kilobits) =>
        ["-b:v", $"{kilobits}k", "-maxrate", $"{kilobits * 3 / 2}k", "-bufsize", $"{kilobits * 2}k"];

    private static int UsualKilobits(ExportSettings s) =>
        (int)Math.Clamp(s.Width * s.Height * s.Rate.Value * (s.Quality switch { ExportQuality.Best => 0.2, ExportQuality.Good => 0.12, _ => 0.06 }) / 1000, 300, 60_000);
}
