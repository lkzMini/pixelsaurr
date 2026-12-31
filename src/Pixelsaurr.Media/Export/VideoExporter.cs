using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.Media.Export;

/// <summary>
/// Exports a timeline (docs/DECISIONS.md D-041). The app makes every picture and every sample with the code of the
/// preview and ffmpeg only compresses them: first the sound to a temporary file, then the picture with that sound next to
/// it. The destination only appears once it is complete.
/// </summary>
public sealed class VideoExporter(IMediaBackend backend, IStillImageLoader? stills, UnfinishedExports unfinished, Action<string>? log = null)
{
    private const int SoundBlockFrames = 4096;
    private const int PicturesAhead = 3;
    private const long StillsCacheBytes = 96L << 20;

    /// <summary>How much of the progress bar the sound takes when there is also a picture to make.</summary>
    private const double SoundShare = 0.05;

    /// <summary>The encoders to try, in order; tests put others in.</summary>
    internal Func<ExportSettings, IReadOnlyList<VideoEncoder>> Encoders { get; init; } = VideoEncoders.For;

    /// <param name="ffmpeg">Path of the executable.</param>
    /// <param name="temporaryDirectory">Where the sound waits for the picture.</param>
    /// <exception cref="ExportException">It could not be made.</exception>
    /// <exception cref="IOException">The destination cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The destination cannot be written.</exception>
    public async Task<ExportResult> ExportAsync(
        ExportSource source, ExportSettings settings, string ffmpeg, string destination, string temporaryDirectory,
        IProgress<ExportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(settings);
        destination = Path.GetFullPath(destination);
        if (source.Duration <= MediaTime.Zero || (!settings.HasVideo && !source.IsAudible))
        {
            throw new ExportException(ExportError.NothingToExport, "the timeline is empty or silent");
        }

        var sameFile = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (source.Files.FirstOrDefault(f => string.Equals(Path.GetFullPath(f), destination, sameFile)) is { } inUse)
        {
            throw new ExportException(ExportError.DestinationInUse, inUse);
        }

        var available = await VideoEncoders.AvailableAsync(ffmpeg, cancellationToken).ConfigureAwait(false);
        var soundEncoder = SoundEncoder(settings.Format);
        if (source.IsAudible && !available.Contains(soundEncoder))
        {
            throw new ExportException(ExportError.EncoderMissing, soundEncoder);
        }

        // Next to the destination, so that putting it in place is a rename and not another copy.
        var part = Path.Combine(
            Path.GetDirectoryName(destination)!, $".{Path.GetFileNameWithoutExtension(destination)}.{Guid.NewGuid().ToString("N")[..8]}{UnfinishedExports.PartExtension}");
        var sound = Path.Combine(temporaryDirectory, $"sound-{Guid.NewGuid():N}{UnfinishedExports.PartExtension}");
        using var note = unfinished.Begin(part, sound);
        Directory.CreateDirectory(temporaryDirectory);
        await File.Create(part).DisposeAsync().ConfigureAwait(false);

        var unreadable = new HashSet<string>(StringComparer.Ordinal);
        ExportResult result;
        if (settings.HasVideo)
        {
            if (source.IsAudible)
            {
                await EncodeSoundAsync(source, settings, ffmpeg, sound, unreadable, f => Report(ExportStage.Sound, f * SoundShare), cancellationToken).ConfigureAwait(false);
            }

            var start = source.IsAudible ? SoundShare : 0;
            var used = await EncodePictureAsync(
                source, settings, ffmpeg, available, source.IsAudible ? sound : null, part, unreadable,
                f => Report(ExportStage.Picture, start + (f * (1 - start))), cancellationToken).ConfigureAwait(false);
            result = new ExportResult(used.Name, used.IsHardware, unreadable);
        }
        else
        {
            await EncodeSoundAsync(source, settings, ffmpeg, part, unreadable, f => Report(ExportStage.Sound, f), cancellationToken).ConfigureAwait(false);
            result = new ExportResult(null, false, unreadable);
        }

        cancellationToken.ThrowIfCancellationRequested();
        File.Move(part, destination, overwrite: true);
        return result;

        void Report(ExportStage stage, double fraction) => progress?.Report(new ExportProgress(stage, Math.Clamp(fraction, 0, 1)));
    }

    /// <summary>
    /// The sound of a WebM starts a few milliseconds before zero, with what Opus needs to begin. FFmpeg 6.1, the one of
    /// Ubuntu 24.04 and Mint 22, would move all of it to zero when joining it with the picture, and it would be heard late.
    /// </summary>
    private static readonly string[] KeepTimes = ["-copyts"];

    private static string SoundEncoder(ExportFormat format) => format switch
    {
        ExportFormat.Mp4 => "aac",
        ExportFormat.WebM => "libopus",
        ExportFormat.Mp3 => "libmp3lame",
        _ => "pcm_s16le",
    };

    private async Task EncodeSoundAsync(
        ExportSource source, ExportSettings settings, string ffmpeg, string output, HashSet<string> unreadable, Action<double> report, CancellationToken cancellationToken)
    {
        string[] rate = settings.Format == ExportFormat.Wav ? [] : ["-b:a", $"{settings.AudioKilobits}k"];
        var container = settings.Format switch { ExportFormat.Mp4 => "mp4", ExportFormat.WebM => "webm", ExportFormat.Mp3 => "mp3", _ => "wav" };
        await using var process = new EncoderProcess(ffmpeg,
        [
            "-y", "-f", "f32le", "-ar", Text(AudioFormat.SampleRate), "-ac", Text(AudioFormat.Channels), "-i", "pipe:0",
            "-c:a", SoundEncoder(settings.Format), .. rate, "-f", container, output,
        ]);
        using var mixer = new AudioMixer(source.Audio, backend.OpenAudio);
        var total = source.Duration.ToRational(1, AudioFormat.SampleRate);
        var samples = new float[SoundBlockFrames * AudioFormat.Channels];
        var bytes = new byte[samples.Length * sizeof(float)];
        for (long at = 0; at < total; at += SoundBlockFrames)
        {
            var frames = (int)Math.Min(SoundBlockFrames, total - at);
            var count = frames * AudioFormat.Channels;
            await Task.Run(() => mixer.MixInto(at, frames, samples, cancellationToken), cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < count; i++)
            {
                samples[i] = Math.Clamp(samples[i], -1f, 1f);
            }

            MemoryMarshal.AsBytes(samples.AsSpan(0, count)).CopyTo(bytes);
            await process.WriteAsync(bytes.AsMemory(0, count * sizeof(float)), cancellationToken).ConfigureAwait(false);
            report((double)at / total);
        }

        await process.FinishAsync(cancellationToken).ConfigureAwait(false);
        unreadable.UnionWith(mixer.UnreadableFiles);
    }

    /// <summary>Tries the encoders in order; one that gives up halfway, as graphics cards may, hands over to the next from the start.</summary>
    private async Task<VideoEncoder> EncodePictureAsync(
        ExportSource source, ExportSettings settings, string ffmpeg, IReadOnlySet<string> available, string? sound, string output,
        HashSet<string> unreadable, Action<double> report, CancellationToken cancellationToken)
    {
        var known = Encoders(settings);
        var candidates = known.Where(e => available.Contains(e.Name)).ToList();
        if (candidates.Count == 0)
        {
            throw new ExportException(ExportError.EncoderMissing, known[^1].Name);
        }

        for (var i = 0; ; i++)
        {
            var encoder = candidates[i];
            var isLast = i == candidates.Count - 1;
            if (!isLast && !await VideoEncoders.WorksAsync(ffmpeg, encoder, settings, cancellationToken).ConfigureAwait(false))
            {
                log?.Invoke($"Export: {encoder.Name} does not work here at {settings.Width}x{settings.Height}");
                continue;
            }

            try
            {
                await EncodeWithAsync(encoder, source, settings, ffmpeg, sound, output, unreadable, report, cancellationToken).ConfigureAwait(false);
                return encoder;
            }
            catch (ExportException ex) when (ex.Error == ExportError.EncodingFailed && !isLast)
            {
                log?.Invoke($"Export: {encoder.Name} failed, going on with the next. {ex.Detail}");
            }
        }
    }

    private async Task EncodeWithAsync(
        VideoEncoder encoder, ExportSource source, ExportSettings settings, string ffmpeg, string? sound, string output,
        HashSet<string> unreadable, Action<double> report, CancellationToken cancellationToken)
    {
        var total = PictureCount(source.Duration, settings.Rate);
        string[] mp4 = settings.Format == ExportFormat.Mp4 ? ["-movflags", "+faststart"] : [];
        await using var process = new EncoderProcess(
            ffmpeg,
            [
                "-y", .. encoder.Setup, "-f", "rawvideo", "-pix_fmt", "yuv420p", "-video_size", $"{Text(settings.Width)}x{Text(settings.Height)}",
                "-framerate", $"{Text(settings.Rate.Numerator)}/{Text(settings.Rate.Denominator)}", "-i", "pipe:0",
                .. sound is null ? (string[])["-map", "0:v"] : [.. KeepTimes, "-i", sound, "-map", "0:v", "-map", "1:a", "-c:a", "copy"],
                .. VideoEncoders.Arguments(encoder, settings), .. mp4,
                "-progress", "pipe:1", "-stats_period", "0.25", "-f", settings.Format == ExportFormat.Mp4 ? "mp4" : "webm", output,
            ],
            frame => report((double)frame / total));

        // Pictures are made on one thread while the ones before them go out.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var ready = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(PicturesAhead) { SingleReader = true, SingleWriter = true });
        var making = Task.Factory.StartNew(
            () => MakePictures(source, settings, total, ready.Writer, unreadable, stop.Token), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            using var colors = new VideoColors(settings.Width, settings.Height);
            var yuv = new byte[colors.ByteCount];
            byte[]? converted = null;
            await foreach (var picture in ready.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                // A photo or a hole is the same picture many times over.
                if (picture != converted)
                {
                    colors.Convert(picture, yuv);
                    converted = picture;
                }

                await process.WriteAsync(yuv, cancellationToken).ConfigureAwait(false);
            }

            await making.ConfigureAwait(false);
            await process.FinishAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await making.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private void MakePictures(
        ExportSource source, ExportSettings settings, long total, ChannelWriter<byte[]> output, HashSet<string> unreadable, CancellationToken cancellationToken)
    {
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try
        {
            using var composer = new FrameComposer(backend, stills, StillsCacheBytes, enlarge: true);
            var black = new byte[settings.Width * settings.Height * 4];
            byte[] picture = black;
            MediaTime? shown = null;
            for (long n = 0; n < total; n++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Always a frame of the project, whatever the rate of the file: the ones that can be seen in the preview.
                var time = settings.Rate.FrameToTime(n);
                if (settings.Rate != source.Picture.FrameRate)
                {
                    time = source.Picture.FrameRate.FloorToFrame(time + new MediaTime(1));
                }

                if (time != shown)
                {
                    picture = Picture(composer, source.Picture, time, settings, black, unreadable, cancellationToken);
                    shown = time;
                }

                output.WriteAsync(picture, cancellationToken).AsTask().GetAwaiter().GetResult();
            }

            output.Complete();
        }
        catch (Exception ex)
        {
            output.Complete(ex);
            throw;
        }
    }

    private byte[] Picture(
        FrameComposer composer, PreviewTimeline timeline, MediaTime time, ExportSettings settings, byte[] black, HashSet<string> unreadable, CancellationToken cancellationToken)
    {
        var clip = timeline.ClipAt(time);
        try
        {
            var frame = composer.FrameAt(timeline, time, settings.Width, settings.Height, cancellationToken);
            if (frame is null)
            {
                return black;
            }

            return frame.Width == settings.Width && frame.Height == settings.Height && frame.Stride == settings.Width * 4
                ? frame.Pixels
                : FrameBlend.OnCanvas(FrameBlend.Fit(frame, settings.Width, settings.Height), settings.Width, settings.Height);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            if (clip is not null && unreadable.Add(clip.Path))
            {
                log?.Invoke($"Export: {clip.Path} at {time}: {ex}");
            }

            return black;
        }
    }

    /// <summary>Pictures that start before the end.</summary>
    internal static long PictureCount(MediaTime duration, FrameRate rate) =>
        Math.Max(1, rate.TimeToFrame(duration - new MediaTime(1)) + 1);

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
