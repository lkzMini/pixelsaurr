namespace Pixelsaurr.Media.Audio.Enhancement;

/// <summary>The short-time spectrum used by the noise analysis and reduction: fixed size radix-2 FFT and window.</summary>
internal static class Spectrum
{
    public const int Size = 1024;
    public const int Hop = Size / 4;
    public const int Bins = Size / 2 + 1;

    /// <summary>Square root of a Hann window: applied before and after, frames every quarter add up to twice the signal.</summary>
    public static readonly float[] Window = [.. Enumerable.Range(0, Size).Select(i => (float)Math.Sin(Math.PI * i / Size))];

    private static readonly (float Re, float Im)[] Twiddles =
        [.. Enumerable.Range(0, Size / 2).Select(i => ((float)Math.Cos(-2 * Math.PI * i / Size), (float)Math.Sin(-2 * Math.PI * i / Size)))];

    /// <summary>In-place FFT of <see cref="Size"/> complex values; the inverse also divides by the size.</summary>
    public static void Transform(float[] re, float[] im, bool inverse = false)
    {
        for (int i = 1, j = 0; i < Size; i++)
        {
            var bit = Size >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var length = 2; length <= Size; length <<= 1)
        {
            var step = Size / length;
            for (var start = 0; start < Size; start += length)
            {
                for (var k = 0; k < length / 2; k++)
                {
                    var (wr, wi) = Twiddles[k * step];
                    if (inverse)
                    {
                        wi = -wi;
                    }

                    var a = start + k;
                    var b = a + length / 2;
                    var tr = re[b] * wr - im[b] * wi;
                    var ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }

        if (inverse)
        {
            for (var i = 0; i < Size; i++)
            {
                re[i] /= Size;
                im[i] /= Size;
            }
        }
    }
}
