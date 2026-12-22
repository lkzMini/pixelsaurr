using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Audio.Enhancement;

/// <summary>
/// The waveform of a file as it sounds through the effects, measured with the same chain that plays it, so the drawing
/// and the sound agree. It is written over an existing waveform a stretch at a time.
/// </summary>
public static class EnhancedWaveform
{
    private const int FramesPerReport = 2 * AudioFormat.SampleRate;

    /// <summary>A copy of <paramref name="waveform"/> whose peaks can be replaced.</summary>
    public static Waveform Copy(Waveform waveform)
    {
        ArgumentNullException.ThrowIfNull(waveform);
        return new Waveform(waveform.Path, waveform.Duration, waveform.BucketCount, [.. waveform.Min], [.. waveform.Max]);
    }

    /// <summary>Fills the buckets from <paramref name="first"/> up to <paramref name="end"/> (not included).</summary>
    /// <param name="progressed">Called every couple of seconds of sound; returning false stops there.</param>
    public static void Render(
        IAudioDecoder source, AudioProcessing processing, Waveform target, int first, int end, Func<bool> progressed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(progressed);
        using var decoder = new ProcessedAudioDecoder(source) { Processing = processing };
        var total = Math.Max(1, target.Duration.ToRational(1, AudioFormat.SampleRate));
        var count = target.BucketCount;
        first = Math.Clamp(first, 0, count);
        end = Math.Clamp(end, first, count);
        var frame = FirstFrame(first);
        var last = FirstFrame(end);
        var bucket = first;
        var (low, high) = (0f, 0f);
        var unreported = 0;
        while (frame < last
            && decoder.ReadAt(MediaTime.FromRational(frame, 1, AudioFormat.SampleRate), cancellationToken) is { } block)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < block.FrameCount && frame < last; i++, frame++)
            {
                var current = (int)Math.Min(count - 1, (long)((Int128)frame * count / total));
                if (current != bucket)
                {
                    Store();
                    bucket = current;
                }

                var left = block.Samples[i * block.Channels];
                var right = block.Samples[i * block.Channels + 1];
                low = Math.Min(low, Math.Min(left, right));
                high = Math.Max(high, Math.Max(left, right));
            }

            unreported += block.FrameCount;
            if (unreported >= FramesPerReport)
            {
                unreported = 0;
                if (!progressed())
                {
                    return;
                }
            }
        }

        Store();
        progressed();

        long FirstFrame(int index) => (long)(((Int128)index * total + count - 1) / count);

        void Store()
        {
            if (bucket < end)
            {
                target.Set(bucket, low, high);
            }

            (low, high) = (0f, 0f);
        }
    }
}
