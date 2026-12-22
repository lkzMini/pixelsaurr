namespace Pixelsaurr.Media.Audio.Enhancement;

/// <summary>
/// What the effects need to know about a whole file: how loud the speech is and what the background noise sounds like
/// (the spectrum of its quietest moments; all zeros when it never goes quiet).
/// </summary>
public sealed record AudioProfile(double SpeechDecibels, float[] Noise)
{
    private const float DigitalSilence = 1e-9f;

    public bool HasNoise => Noise.Any(n => n > 0);

    /// <summary>Level of the quiet moments, in decibels below full scale.</summary>
    public double NoiseDecibels { get; init; } = -120;

    /// <summary>How far apart the loud and the soft moments of the speech are.</summary>
    public double SpreadDecibels { get; init; } = 20;

    /// <summary>Reads the file twice: first the level of every moment, then the spectrum of the quiet ones.</summary>
    public static AudioProfile Analyze(Func<IAudioDecoder> open, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(open);
        var powers = new List<float>();
        ForEachFrame(open, frame => powers.Add(Power(frame)), cancellationToken);
        var audible = powers.Where(p => p > DigitalSilence).Order().ToList();
        if (audible.Count == 0)
        {
            return new AudioProfile(-60, new float[Spectrum.Bins]);
        }

        // Speech is what stands clearly above the quiet tenth; noise is what stays close to it.
        var floor = audible[audible.Count / 10];
        var loud = audible.Where(p => p > floor * 10).ToList();
        var speech = loud.Count > 0 ? loud.Average() : audible.Average();
        var sorted = (loud.Count > 0 ? loud : audible).Order().ToList();
        var spread = 10 * Math.Log10(sorted[sorted.Count * 95 / 100] / sorted[sorted.Count / 4]);
        var noise = new float[Spectrum.Bins];
        if (floor * 10 < speech)
        {
            var re = new float[Spectrum.Size];
            var im = new float[Spectrum.Size];
            var count = 0;
            var index = 0;
            ForEachFrame(
                open,
                frame =>
                {
                    var power = powers[index++];
                    if (power <= DigitalSilence || power > floor * 2)
                    {
                        return;
                    }

                    for (var i = 0; i < Spectrum.Size; i++)
                    {
                        re[i] = frame[i] * Spectrum.Window[i];
                        im[i] = 0;
                    }

                    Spectrum.Transform(re, im);
                    for (var k = 0; k < Spectrum.Bins; k++)
                    {
                        noise[k] += MathF.Sqrt(re[k] * re[k] + im[k] * im[k]);
                    }

                    count++;
                },
                cancellationToken);
            for (var k = 0; count > 0 && k < Spectrum.Bins; k++)
            {
                noise[k] /= count;
            }
        }

        return new AudioProfile(10 * Math.Log10(speech), noise) { NoiseDecibels = 10 * Math.Log10(floor), SpreadDecibels = spread };
    }

    private static float Power(float[] frame)
    {
        var sum = 0f;
        foreach (var sample in frame)
        {
            sum += sample * sample;
        }

        return sum / frame.Length;
    }

    /// <summary>Calls <paramref name="action"/> with consecutive whole frames of the file, mixed down to one channel.</summary>
    private static void ForEachFrame(Func<IAudioDecoder> open, Action<float[]> action, CancellationToken cancellationToken)
    {
        using var decoder = open();
        var frame = new float[Spectrum.Size];
        var filled = 0;
        while (decoder.ReadNext(cancellationToken) is { } block)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < block.FrameCount; i++)
            {
                var sum = 0f;
                for (var channel = 0; channel < block.Channels; channel++)
                {
                    sum += block.Samples[i * block.Channels + channel];
                }

                frame[filled++] = sum / block.Channels;
                if (filled == frame.Length)
                {
                    action(frame);
                    filled = 0;
                }
            }
        }
    }
}
