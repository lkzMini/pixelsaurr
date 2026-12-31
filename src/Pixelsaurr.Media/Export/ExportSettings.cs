using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.Media.Export;

public enum ExportFormat
{
    /// <summary>H.264 and AAC, which everything plays.</summary>
    Mp4,

    /// <summary>VP9 and Opus: smaller and free, slower to make.</summary>
    WebM,
    Mp3,
    Wav,
}

public enum ExportQuality
{
    Best,
    Good,
    Small,
}

/// <param name="VideoKilobits">Fixed bit rate of the picture instead of <paramref name="Quality"/>.</param>
/// <param name="AudioKilobits">Bit rate of the sound; WAV has none.</param>
/// <param name="UseHardware">Let the graphics card compress the picture when it can.</param>
public sealed record ExportSettings(
    ExportFormat Format, int Width, int Height, FrameRate Rate, ExportQuality Quality = ExportQuality.Good,
    int? VideoKilobits = null, int AudioKilobits = 192, bool UseHardware = true)
{
    public const int MinSide = 16;
    public const int MaxSide = 8192;

    public bool HasVideo => IsVideo(Format);

    public static bool IsVideo(ExportFormat format) => format is ExportFormat.Mp4 or ExportFormat.WebM;

    public static string Extension(ExportFormat format) => format switch
    {
        ExportFormat.Mp4 => ".mp4",
        ExportFormat.WebM => ".webm",
        ExportFormat.Mp3 => ".mp3",
        _ => ".wav",
    };

    /// <summary>
    /// The size that keeps the project's shape for a quality named by its short side (1080, 720…), as "1080p" means it:
    /// 16:9 gives 1920 × 1080, an upright 9:16 gives 1080 × 1920, and wider or narrower shapes fit inside. Null = the
    /// project's own size. Encoders need even numbers.
    /// </summary>
    public static (int Width, int Height) SizeFor(int projectWidth, int projectHeight, int? shortSide)
    {
        var scale = 1.0;
        if (shortSide is { } side)
        {
            var longSide = side * 16 / 9.0;
            scale = Math.Min(longSide / Math.Max(projectWidth, projectHeight), side / (double)Math.Min(projectWidth, projectHeight));
        }

        return (Even(projectWidth * scale), Even(projectHeight * scale));
    }

    /// <summary>The size that keeps the project's shape for an exact height.</summary>
    public static (int Width, int Height) SizeForHeight(int projectWidth, int projectHeight, int height)
    {
        var scale = Math.Min(Math.Clamp(height, MinSide, MaxSide) / (double)projectHeight, MaxSide / (double)projectWidth);
        return (Even(projectWidth * scale), Even(projectHeight * scale));
    }

    private static int Even(double value) => Math.Clamp((int)Math.Round(value / 2) * 2, MinSide, MaxSide);
}

/// <summary>An immutable copy of everything an export reads, so that the project can go on being edited meanwhile.</summary>
/// <param name="Audio">The sound with its effects already measured (see <see cref="AudioTimeline.From"/>).</param>
public sealed record ExportSource(PreviewTimeline Picture, AudioTimeline Audio, MediaTime Duration)
{
    /// <summary>Every file it reads. Titles have no file.</summary>
    public IReadOnlyCollection<string> Files { get; } =
        [.. Picture.Clips.Where(c => c.Kind != MediaKind.Title).Select(c => c.Path).Concat(Audio.Tracks.SelectMany(t => t.Clips).Select(c => c.Path)).Distinct(StringComparer.Ordinal)];

    /// <summary>Some sound would be heard: a clip on a row that is neither muted nor left out by "solo".</summary>
    public bool IsAudible => Audio.Tracks.Any(t => t is { IsAudible: true, Volume: > 0 } && t.Clips.Any(c => c.Volume > 0));

    public static ExportSource From(VideoDocument document, AudioTimeline audio)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new ExportSource(PreviewTimeline.From(document), audio, document.Duration);
    }
}

public enum ExportStage
{
    Sound,
    Picture,
}

/// <param name="Fraction">0 to 1 over the whole export.</param>
public readonly record struct ExportProgress(ExportStage Stage, double Fraction);

/// <param name="Encoder">The FFmpeg encoder that made the picture, or null when there is only sound.</param>
/// <param name="UnreadableFiles">Files that failed on the way and came out as black or silence, as in the preview.</param>
public sealed record ExportResult(string? Encoder, bool UsedHardware, IReadOnlyCollection<string> UnreadableFiles);

public enum ExportError
{
    /// <summary>There is no ffmpeg, or what is there does not run.</summary>
    FfmpegMissing,

    /// <summary>This ffmpeg was built without a codec the format needs.</summary>
    EncoderMissing,

    /// <summary>The timeline is empty, or silent when only its sound was asked for.</summary>
    NothingToExport,

    /// <summary>The destination is one of the files of the project.</summary>
    DestinationInUse,
    DiskFull,
    EncodingFailed,
}

/// <summary>An export that could not be made; nothing was left on disk, and an older file with that name is untouched.</summary>
public sealed class ExportException(ExportError error, string detail, Exception? innerException = null)
    : Exception($"{error}: {detail}", innerException)
{
    public ExportError Error { get; } = error;

    public string Detail { get; } = detail;
}
