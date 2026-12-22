namespace Pixelsaurr.Media.Audio.Enhancement;

/// <summary>
/// Streaming spectral subtraction of one channel: each frequency is turned down the closer it is to the noise profile.
/// Output comes in the same order and alignment as the input, a little behind it.
/// </summary>
public sealed class NoiseReducer
{
    private const int Lead = Spectrum.Size - Spectrum.Hop;

    private readonly float[] _input = new float[Spectrum.Size];
    private readonly float[] _overlap = new float[Spectrum.Size];
    private readonly float[] _re = new float[Spectrum.Size];
    private readonly float[] _im = new float[Spectrum.Size];
    private readonly float[] _gains = [.. Enumerable.Repeat(1f, Spectrum.Bins)];
    private int _filled = Lead;
    private int _toDrop = Lead;

    /// <summary>The most a frequency of pure noise is turned down.</summary>
    public static double MaxReductionDecibels(double amount) => 8 + 22 * amount;

    /// <param name="amount">0 leaves the sound as it is, up to 1.</param>
    internal void Process(float sample, float[] noise, double amount, List<float> output)
    {
        _input[_filled++] = sample;
        if (_filled < Spectrum.Size)
        {
            return;
        }

        Frame(noise, amount);
        for (var i = 0; i < Spectrum.Hop; i++)
        {
            if (_toDrop > 0)
            {
                _toDrop--;
            }
            else
            {
                output.Add(_overlap[i]);
            }
        }

        Array.Copy(_overlap, Spectrum.Hop, _overlap, 0, Lead);
        Array.Clear(_overlap, Lead, Spectrum.Hop);
        Array.Copy(_input, Spectrum.Hop, _input, 0, Lead);
        _filled = Lead;
    }

    private void Frame(float[] noise, double amount)
    {
        // With nothing to remove the transforms would only give the input back: skip them, the drawing is much faster.
        if (amount <= 0)
        {
            for (var i = 0; i < Spectrum.Size; i++)
            {
                _overlap[i] += _input[i] * Spectrum.Window[i] * Spectrum.Window[i] * 0.5f;
            }

            Array.Fill(_gains, 1f);
            return;
        }

        for (var i = 0; i < Spectrum.Size; i++)
        {
            _re[i] = _input[i] * Spectrum.Window[i];
            _im[i] = 0;
        }

        Spectrum.Transform(_re, _im);
        var strength = (float)(1 + 1.5 * amount);
        var floor = (float)Math.Pow(10, -MaxReductionDecibels(amount) / 20);
        for (var k = 0; k < Spectrum.Bins; k++)
        {
            var magnitude = MathF.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]);
            var gain = magnitude <= 0 ? 1f : Math.Max(floor, 1 - strength * noise[k] / magnitude);

            // Opens at once, closes gradually: otherwise the leftover noise warbles.
            _gains[k] = gain >= _gains[k] ? gain : 0.7f * _gains[k] + 0.3f * gain;
            _re[k] *= _gains[k];
            _im[k] *= _gains[k];
            if (k > 0 && k < Spectrum.Size / 2)
            {
                _re[Spectrum.Size - k] = _re[k];
                _im[Spectrum.Size - k] = -_im[k];
            }
        }

        Spectrum.Transform(_re, _im, inverse: true);
        for (var i = 0; i < Spectrum.Size; i++)
        {
            _overlap[i] += _re[i] * Spectrum.Window[i] * 0.5f;
        }
    }
}
