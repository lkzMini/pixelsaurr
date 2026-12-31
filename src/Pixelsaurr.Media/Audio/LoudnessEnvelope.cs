using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Audio;

/// <summary>
/// How loud a file is from moment to moment, listening mainly to the band of the voice so that hum, rumble and hiss
/// weigh little. It is what the pauses are found with.
/// </summary>
public sealed class LoudnessEnvelope(float[] decibels)
{
    private const int StepFrames = AudioFormat.SampleRate / Silences.StepsPerSecond;

    public float[] Decibels { get; } = decibels;

    public static LoudnessEnvelope Analyze(Func<IAudioDecoder> open, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(open);
        using var decoder = open();
        var levels = new List<float>();
        var highPass = Math.Exp(-2 * Math.PI * 150 / AudioFormat.SampleRate);
        var lowPass = 1 - Math.Exp(-2 * Math.PI * 4000 / AudioFormat.SampleRate);
        double previous = 0, high = 0, band = 0, sum = 0;
        var filled = 0;
        while (decoder.ReadNext(cancellationToken) is { } block)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < block.FrameCount; i++)
            {
                double sample = 0;
                for (var channel = 0; channel < block.Channels; channel++)
                {
                    sample += block.Samples[i * block.Channels + channel];
                }

                sample /= block.Channels;
                high = highPass * (high + sample - previous);
                previous = sample;
                band += lowPass * (high - band);
                sum += band * band;
                if (++filled == StepFrames)
                {
                    levels.Add(ToDecibels(sum / filled));
                    sum = 0;
                    filled = 0;
                }
            }
        }

        if (filled > 0)
        {
            levels.Add(ToDecibels(sum / filled));
        }

        return new LoudnessEnvelope([.. levels]);
    }

    /// <summary>The level at a moment of the file; nothing outside it.</summary>
    public float At(double seconds)
    {
        var index = (int)Math.Floor(seconds * Silences.StepsPerSecond + 1e-6);
        return index >= 0 && index < Decibels.Length ? Decibels[index] : Silences.Nothing;
    }

    /// <summary>
    /// The levels of a row of clips along the timeline, one for every step up to <paramref name="duration"/>. Where no
    /// clip plays there is nothing. Null while a file has not been measured.
    /// </summary>
    public static float[]? Along(IEnumerable<AudioClip> clips, Func<string, LoudnessEnvelope?> of, MediaTime duration)
    {
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(of);
        var levels = new float[(int)Math.Ceiling(duration.TotalSeconds * Silences.StepsPerSecond - 1e-6)];
        Array.Fill(levels, Silences.Nothing);
        foreach (var clip in clips)
        {
            if (of(clip.Path) is not { } envelope)
            {
                return null;
            }

            if (clip.Volume <= 0)
            {
                continue;
            }

            var gain = (float)(20 * Math.Log10(clip.Volume));
            var start = clip.Start.TotalSeconds;
            var last = Math.Min(levels.Length, (int)Math.Round((start + clip.Duration.TotalSeconds) * Silences.StepsPerSecond));
            for (var i = Math.Max(0, (int)Math.Round(start * Silences.StepsPerSecond)); i < last; i++)
            {
                var source = clip.SourceIn.TotalSeconds + (i / (double)Silences.StepsPerSecond - start) * clip.Speed;
                levels[i] = Math.Max(levels[i], Math.Max(Silences.Nothing, envelope.At(source) + gain));
            }
        }

        return levels;
    }

    private static float ToDecibels(double power) => power <= 1e-12 ? Silences.Nothing : (float)(10 * Math.Log10(power));
}
