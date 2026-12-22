using Pixelsaurr.Core.Documents;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>What improving a photo needs to know about it: its tones and the colour of its greys.</summary>
/// <param name="Black">Luminance (0 to 1) that should be black.</param>
/// <param name="White">Luminance that should be white.</param>
/// <param name="Gamma">What brings the middle tones to a middle grey.</param>
/// <param name="Red">What red has to be multiplied by for the greys to be grey; the same with the others.</param>
public sealed record PhotoMeasure(double Black, double White, double Gamma, double Red, double Green, double Blue)
{
    private const int MostSamples = 400_000;

    /// <summary>Above this difference between channels, a pixel has a colour of its own and says nothing about the light.</summary>
    private const int MostGreyChroma = 40;

    public static PhotoMeasure Of(PixelBuffer pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        var data = pixels.Pixels;
        var count = data.Length / 4;
        var step = Math.Max(1, count / MostSamples) | 1;
        var histogram = new int[256];
        var total = 0;
        double r = 0, g = 0, b = 0;
        var greys = 0;
        for (var i = 0; i < count; i += step)
        {
            var p = i * 4;
            if (data[p + 3] < 128)
            {
                continue;
            }

            var (blue, green, red) = (data[p] * 255 / data[p + 3], data[p + 1] * 255 / data[p + 3], data[p + 2] * 255 / data[p + 3]);
            var luminance = Math.Min(255, ((red * 54) + (green * 183) + (blue * 19)) >> 8);
            histogram[luminance]++;
            total++;
            if (luminance is > 40 and < 235 && Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue)) < MostGreyChroma)
            {
                (r, g, b, greys) = (r + red, g + green, b + blue, greys + 1);
            }
        }

        if (total == 0)
        {
            return new PhotoMeasure(0, 1, 1, 1, 1, 1);
        }

        // Not stretched without limit: a picture of fog has to go on being one.
        var black = Math.Min(Percentile(histogram, total, 0.003), 60) / 255.0;
        var white = Math.Max(Percentile(histogram, total, 0.997), 170) / 255.0;
        var middle = Math.Clamp(((Percentile(histogram, total, 0.5) / 255.0) - black) / (white - black), 0.02, 0.98);
        var gamma = Math.Clamp(Math.Pow(Math.Log(middle) / Math.Log(0.46), 0.6), 0.75, 1.7);
        if (greys < total * 0.04)
        {
            return new PhotoMeasure(black, white, gamma, 1, 1, 1);
        }

        var average = ((0.2126 * r) + (0.7152 * g) + (0.0722 * b)) / greys;
        double Gain(double channel) => Math.Clamp(average * greys / channel, 0.85, 1.18);
        return new PhotoMeasure(black, white, gamma, Gain(r), Gain(g), Gain(b));
    }

    /// <summary>The values that go to <see cref="Adjustments.Apply"/> after those of the sliders.</summary>
    public double[] ToValues() => [Black, White, Gamma, Red, Green, Blue];

    private static int Percentile(int[] histogram, int total, double share)
    {
        var left = total * share;
        for (var i = 0; i < 256; i++)
        {
            left -= histogram[i];
            if (left < 0)
            {
                return i;
            }
        }

        return 255;
    }
}

/// <summary>Brightens or darkens only the dark areas, or only the bright ones, of a picture.</summary>
/// <remarks>
/// What decides is the light of the area and not of the pixel, or the detail would be lost. The area is told with a
/// guided filter on a small copy, which does not leave a halo along the edges.
/// </remarks>
internal sealed class ShadowsHighlights
{
    private const int Side = 480;
    private const int Areas = 64;

    private readonly PixelBuffer _source;
    private readonly int _width;
    private readonly int _height;
    private readonly float[] _slope;
    private readonly float[] _base;

    /// <summary>For each light of the area and of the pixel, what to multiply the pixel by.</summary>
    private readonly float[] _gain = new float[Areas * 256];

    public ShadowsHighlights(PixelBuffer source, double shadows, double highlights)
    {
        _source = source;
        var scale = Math.Min(1, (double)Side / Math.Max(source.Width, source.Height));
        (_width, _height) = (Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
        var light = Shrink();
        (_slope, _base) = Guide(light, Math.Max(2, Math.Max(_width, _height) / 24));
        for (var area = 0; area < Areas; area++)
        {
            var a = area / (Areas - 1.0);
            var lift = Math.Pow(2, -1.3 * shadows * Math.Pow(Math.Max(0, 1 - (a / 0.6)), 1.5));
            var drop = Math.Pow(2, highlights * Math.Pow(Math.Max(0, (a - 0.4) / 0.6), 1.5));
            for (var i = 1; i < 256; i++)
            {
                var y = i / 255.0;
                var to = 1 - Math.Pow(1 - Math.Pow(y, lift), drop);
                _gain[(area * 256) + i] = (float)Math.Min(to / y, 6);
            }
        }
    }

    public void Render(PixelBuffer target, int targetX, int targetY, int y0, int rows)
    {
        for (var y = y0; y < y0 + rows; y++)
        {
            var source = _source.Pixels.AsSpan(y * _source.Stride, _source.Stride);
            var output = target.Pixels.AsSpan(((targetY + y) * target.Stride) + (targetX * 4), _source.Stride);
            var (row0, row1, ty) = Around(y, _source.Height, _height);
            for (var x = 0; x < _source.Width; x++)
            {
                var p = x * 4;
                int alpha = source[p + 3];
                if (alpha == 0)
                {
                    output.Slice(p, 4).Clear();
                    continue;
                }

                var light = ((source[p + 2] * 54) + (source[p + 1] * 183) + (source[p] * 19)) >> 8;
                light = alpha == 255 ? light : Math.Min(255, light * 255 / alpha);
                var (column0, column1, tx) = Around(x, _source.Width, _width);
                var slope = Between(_slope, row0, row1, column0, column1, tx, ty);
                var area = (slope * light) + Between(_base, row0, row1, column0, column1, tx, ty);
                var gain = _gain[((int)Math.Clamp(area * (Areas - 1) / 255, 0, Areas - 1) * 256) + light];
                for (var c = 0; c < 3; c++)
                {
                    output[p + c] = (byte)Math.Min((source[p + c] * gain) + 0.5f, alpha);
                }

                output[p + 3] = (byte)alpha;
            }
        }
    }

    private float Between(float[] values, int row0, int row1, int column0, int column1, float tx, float ty)
    {
        var top = values[(row0 * _width) + column0] + ((values[(row0 * _width) + column1] - values[(row0 * _width) + column0]) * tx);
        var bottom = values[(row1 * _width) + column0] + ((values[(row1 * _width) + column1] - values[(row1 * _width) + column0]) * tx);
        return top + ((bottom - top) * ty);
    }

    private static (int Before, int After, float Part) Around(int position, int size, int smallSize)
    {
        var at = Math.Clamp(((position + 0.5f) * smallSize / size) - 0.5f, 0, smallSize - 1);
        var before = (int)at;
        return (before, Math.Min(before + 1, smallSize - 1), at - before);
    }

    private float[] Shrink()
    {
        var light = new float[_width * _height];
        using var pinned = new PinnedPixels(_source);
        using var image = pinned.CreateImage();
        using var small = new SKBitmap(PinnedPixels.Layout.WithSize(_width, _height));
        using var pixmap = small.PeekPixels();
        image.ScalePixels(pixmap, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        var pixels = small.GetPixelSpan();
        for (var i = 0; i < light.Length; i++)
        {
            var p = i * 4;
            var alpha = Math.Max((int)pixels[p + 3], 1);
            light[i] = Math.Min(255, ((pixels[p + 2] * 0.2126f) + (pixels[p + 1] * 0.7152f) + (pixels[p] * 0.0722f)) * 255 / alpha);
        }

        return light;
    }

    /// <summary>For each area, the line (slope and base) that gives its light from that of a pixel.</summary>
    private (float[] Slope, float[] Base) Guide(float[] light, int radius)
    {
        const float Edge = 26 * 26;
        var mean = Average(light, radius);
        var squares = Average([.. light.Select(v => v * v)], radius);
        var slope = new float[light.Length];
        for (var i = 0; i < slope.Length; i++)
        {
            var variance = Math.Max(0, squares[i] - (mean[i] * mean[i]));
            slope[i] = variance / (variance + Edge);
        }

        var start = new float[light.Length];
        for (var i = 0; i < start.Length; i++)
        {
            start[i] = mean[i] * (1 - slope[i]);
        }

        return (Average(slope, radius), Average(start, radius));
    }

    private float[] Average(float[] values, int radius) =>
        AverageRows(AverageRows(values, _width, _height, radius), _height, _width, radius);

    /// <summary>The average of each row's neighbours, turned over so that doing it twice covers both directions.</summary>
    private static float[] AverageRows(float[] values, int width, int height, int radius)
    {
        var result = new float[values.Length];
        for (var y = 0; y < height; y++)
        {
            double sum = 0;
            var count = 0;
            for (var x = -radius; x < width; x++)
            {
                if (x + radius < width)
                {
                    sum += values[(y * width) + x + radius];
                    count++;
                }

                if (x - radius - 1 >= 0)
                {
                    sum -= values[(y * width) + x - radius - 1];
                    count--;
                }

                if (x >= 0)
                {
                    result[(x * height) + y] = (float)(sum / count);
                }
            }
        }

        return result;
    }
}
