using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Media.Audio.Enhancement;

/// <summary>What to do to a clip's sound: the track's settings and what was measured in its file.</summary>
public sealed record AudioProcessing(AudioEnhancement Settings, AudioProfile Profile);

/// <summary>
/// The effects in order for one stereo stream: noise reduction, loudness, tone, compression and a limiter that keeps the
/// result below full scale. Every stage is always present, so effects can be switched while playing.
/// </summary>
internal sealed class VoiceChain
{
    private const float LimitFrom = 0.89f;

    private readonly NoiseReducer[] _noise = [new(), new()];
    private readonly List<float>[] _cleaned = [[], []];
    private readonly Biquad _bass = new();
    private readonly Biquad _mid = new();
    private readonly Biquad _treble = new();
    private readonly double _attack = Math.Exp(-1.0 / (0.01 * AudioFormat.SampleRate));
    private readonly double _release = Math.Exp(-1.0 / (0.15 * AudioFormat.SampleRate));

    private AudioProcessing? _processing;
    private float _gain = 1;
    private double _threshold;
    private double _ratio = 1;
    private float _makeup = 1;
    private double _envelope;

    public void Update(AudioProcessing processing)
    {
        if (ReferenceEquals(processing, _processing))
        {
            return;
        }

        _processing = processing;
        var settings = processing.Settings;
        var speech = processing.Profile.SpeechDecibels;
        var loudness = settings.Normalizes ? Math.Clamp(settings.TargetDecibels - speech, -20, 30) : 0;
        _gain = (float)Math.Pow(10, loudness / 20);
        _bass.LowShelf(200, settings.Equalizes ? settings.Bass : 0);
        _mid.Peak(1800, 0.7, settings.Equalizes ? settings.Mid : 0);
        _treble.HighShelf(5000, settings.Equalizes ? settings.Treble : 0);

        // The threshold follows the speech, so a quiet recording is compressed like a loud one.
        _threshold = speech + loudness - 4;
        _ratio = settings.Compresses ? 1 + 3 * settings.CompressionAmount : 1;
        _makeup = (float)Math.Pow(10, 6 * (1 - 1 / _ratio) / 20);
    }

    /// <summary>Takes interleaved stereo and appends to <paramref name="output"/> what is ready, in the same format.</summary>
    public void Process(ReadOnlySpan<float> input, List<float> output)
    {
        if (_processing is not { } processing)
        {
            throw new InvalidOperationException("The chain has no settings.");
        }

        var amount = processing.Settings.ReducesNoise ? processing.Settings.NoiseAmount : 0;
        for (var i = 0; i + 1 < input.Length; i += 2)
        {
            _noise[0].Process(input[i], processing.Profile.Noise, amount, _cleaned[0]);
            _noise[1].Process(input[i + 1], processing.Profile.Noise, amount, _cleaned[1]);
        }

        for (var i = 0; i < _cleaned[0].Count; i++)
        {
            var left = Tone(_cleaned[0][i] * _gain, 0);
            var right = Tone(_cleaned[1][i] * _gain, 1);
            var reduction = Compress(Math.Max(Math.Abs(left), Math.Abs(right)));
            output.Add(Limit(left * reduction));
            output.Add(Limit(right * reduction));
        }

        _cleaned[0].Clear();
        _cleaned[1].Clear();
    }

    private float Tone(float sample, int channel) =>
        _treble.Process(_mid.Process(_bass.Process(sample, channel), channel), channel);

    private float Compress(float level)
    {
        var coefficient = level > _envelope ? _attack : _release;
        _envelope = coefficient * _envelope + (1 - coefficient) * level;
        if (_ratio <= 1)
        {
            return 1;
        }

        var over = 20 * Math.Log10(Math.Max(_envelope, 1e-6)) - _threshold;
        return _makeup * (over <= 0 ? 1 : (float)Math.Pow(10, over * (1 / _ratio - 1) / 20));
    }

    private static float Limit(float sample)
    {
        var size = Math.Abs(sample);
        return size <= LimitFrom
            ? sample
            : Math.Sign(sample) * (LimitFrom + (1 - LimitFrom) * MathF.Tanh((size - LimitFrom) / (1 - LimitFrom)));
    }
}
