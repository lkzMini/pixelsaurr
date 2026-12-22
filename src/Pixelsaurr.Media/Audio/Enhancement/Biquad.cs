namespace Pixelsaurr.Media.Audio.Enhancement;

/// <summary>
/// Second order filter for two channels (the formulas of the Audio EQ Cookbook). The coefficients can change while it
/// runs without clicks, because the state is kept.
/// </summary>
internal sealed class Biquad
{
    private readonly double[] _z1 = new double[2];
    private readonly double[] _z2 = new double[2];
    private double _b0 = 1;
    private double _b1;
    private double _b2;
    private double _a1;
    private double _a2;

    public void LowShelf(double frequency, double decibels) => Shelf(frequency, decibels, high: false);

    public void HighShelf(double frequency, double decibels) => Shelf(frequency, decibels, high: true);

    public void Peak(double frequency, double q, double decibels)
    {
        var a = Math.Pow(10, decibels / 40);
        var w = 2 * Math.PI * frequency / AudioFormat.SampleRate;
        var alpha = Math.Sin(w) / (2 * q);
        var cos = Math.Cos(w);
        Set(1 + alpha * a, -2 * cos, 1 - alpha * a, 1 + alpha / a, -2 * cos, 1 - alpha / a);
    }

    public float Process(float input, int channel)
    {
        var output = _b0 * input + _z1[channel];
        _z1[channel] = _b1 * input - _a1 * output + _z2[channel];
        _z2[channel] = _b2 * input - _a2 * output;
        return (float)output;
    }

    private void Shelf(double frequency, double decibels, bool high)
    {
        var a = Math.Pow(10, decibels / 40);
        var w = 2 * Math.PI * frequency / AudioFormat.SampleRate;
        var cos = Math.Cos(w);
        var beta = Math.Sin(w) * Math.Sqrt(2 * a);
        var s = high ? -1 : 1;
        Set(
            a * (a + 1 - s * (a - 1) * cos + beta),
            s * 2 * a * (a - 1 - s * (a + 1) * cos),
            a * (a + 1 - s * (a - 1) * cos - beta),
            a + 1 + s * (a - 1) * cos + beta,
            s * -2 * (a - 1 + s * (a + 1) * cos),
            a + 1 + s * (a - 1) * cos - beta);
    }

    private void Set(double b0, double b1, double b2, double a0, double a1, double a2) =>
        (_b0, _b1, _b2, _a1, _a2) = (b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
}
