using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

public enum AdjustmentKind
{
    Improve,
    Temperature,
    ShadowsHighlights,
    Vignette,
    BrightnessContrast,
    HueSaturation,
    Exposure,
    Levels,
    Grayscale,
    Invert,
    GaussianBlur,
    Sharpen,

    /// <summary>Needs what is background as its selection.</summary>
    BlurBackground,
    BrightenSubject,
}

/// <summary>One slider of an adjustment; <see cref="Key"/> is the localization key of its label.</summary>
public sealed record AdjustmentParameter(string Key, double Minimum, double Maximum, double Default, double Step = 1);

/// <summary>
/// Image adjustments. Color adjustments are Skia color filters (lookup tables or a color matrix, which Skia applies
/// to unpremultiplied colors); blur and sharpen use Skia's Gaussian blur. Work is split into bands processed
/// in parallel and checked for cancellation between bands, so live previews stay responsive.
/// </summary>
public static class Adjustments
{
    private const int BandHeight = 128;

    private static readonly byte[] Identity = [.. Enumerable.Range(0, 256).Select(i => (byte)i)];

    public static IReadOnlyList<AdjustmentParameter> Parameters(AdjustmentKind kind) => kind switch
    {
        AdjustmentKind.Improve => [new("Adjust_Strength", 0, 100, 70)],
        AdjustmentKind.Temperature => [new("Adjust_Warmth", -100, 100, 0), new("Adjust_Tint", -100, 100, 0)],
        AdjustmentKind.ShadowsHighlights => [new("Adjust_Shadows", -100, 100, 0), new("Adjust_Highlights", -100, 100, 0)],
        AdjustmentKind.Vignette => [new("Adjust_Strength", 0, 100, 50), new("Adjust_Reach", 0, 100, 50)],
        AdjustmentKind.BrightnessContrast => [new("Adjust_Brightness", -100, 100, 0), new("Adjust_Contrast", -100, 100, 0)],
        AdjustmentKind.HueSaturation => [new("Adjust_Hue", -180, 180, 0), new("Adjust_Saturation", -100, 100, 0), new("Adjust_Lightness", -100, 100, 0)],
        AdjustmentKind.Exposure => [new("Adjust_Exposure", -5, 5, 0, 0.05), new("Adjust_Gamma", 0.1, 3, 1, 0.01)],
        AdjustmentKind.Levels =>
        [
            new("Adjust_InputBlack", 0, 254, 0), new("Adjust_InputWhite", 1, 255, 255), new("Adjust_Gamma", 0.1, 3, 1, 0.01),
            new("Adjust_OutputBlack", 0, 255, 0), new("Adjust_OutputWhite", 0, 255, 255),
        ],
        AdjustmentKind.GaussianBlur => [new("Adjust_Radius", 0.5, 100, 4, 0.5)],
        AdjustmentKind.Sharpen => [new("Adjust_Amount", 0, 300, 100), new("Adjust_Radius", 0.5, 20, 1.5, 0.1)],
        AdjustmentKind.BlurBackground => [new("Adjust_Strength", 0, 100, 35)],
        AdjustmentKind.BrightenSubject => [new("Adjust_Strength", 0, 100, 35)],
        _ => [],
    };

    /// <summary>What the adjustment needs to know about the picture, to add after the values of its sliders.</summary>
    public static bool OnlyColors(AdjustmentKind kind) => kind is AdjustmentKind.Improve or AdjustmentKind.Temperature or AdjustmentKind.BrightnessContrast
        or AdjustmentKind.HueSaturation or AdjustmentKind.Exposure or AdjustmentKind.Levels or AdjustmentKind.Grayscale or AdjustmentKind.Invert;

    public static double[] Measure(AdjustmentKind kind, PixelBuffer source) => kind == AdjustmentKind.Improve ? PhotoMeasure.Of(source).ToValues() : [];

    /// <summary>
    /// Writes the adjusted <paramref name="source"/> (a copy of <paramref name="rect"/> before the adjustment) into
    /// <paramref name="target"/> at <paramref name="rect"/>, blended through the selection mask if there is one.
    /// </summary>
    public static void Apply(AdjustmentKind kind, IReadOnlyList<double> values, PixelBuffer source, PixelBuffer target, PixelRect rect,
        RasterSelection? selection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (source.Width != rect.Width || source.Height != rect.Height)
        {
            throw new ArgumentException("The source must be the size of the region.", nameof(source));
        }

        using var sourcePinned = new PinnedPixels(source);
        using var sourceImage = sourcePinned.CreateImage();
        using var targetPinned = new PinnedPixels(target);
        var bands = (rect.Height + BandHeight - 1) / BandHeight;
        var areas = kind == AdjustmentKind.ShadowsHighlights ? new ShadowsHighlights(source, values[0] / 100, values[1] / 100) : null;
        using var blur = kind == AdjustmentKind.BlurBackground
            ? new BackgroundBlur(source, sourceImage, rect, Math.Max(target.Width, target.Height), selection ?? throw new ArgumentNullException(nameof(selection)), values[0] / 100)
            : null;
        var options = new ParallelOptions { CancellationToken = cancellationToken };
        Parallel.For(0, bands, options, band =>
        {
            var y0 = band * BandHeight;
            var rows = Math.Min(BandHeight, rect.Height - y0);
            var info = PinnedPixels.Layout.WithSize(rect.Width, rows);
            var address = targetPinned.Address + (((rect.Y + y0) * target.Stride) + (rect.X * 4));
            if (areas is not null)
            {
                areas.Render(target, rect.X, rect.Y, y0, rows);
            }
            else if (kind == AdjustmentKind.Vignette)
            {
                Vignette(source, target, rect, y0, rows, values[0] / 100, values[1] / 100);
            }
            else
            {
                using var surface = SKSurface.Create(info, address, target.Stride);
                var canvas = surface.Canvas;
                canvas.Translate(0, -y0);
                if (blur is null)
                {
                    Render(kind, values, sourceImage, canvas);
                }
                else
                {
                    blur.Render(canvas, target, y0, rows);
                }

                surface.Flush();
            }

            if (kind == AdjustmentKind.Sharpen)
            {
                Unsharp(source, target, rect, y0, rows, values[0] / 100);
            }

            if (selection is not null)
            {
                BlendThroughMask(source, target, rect, y0, rows, selection);
            }
        });
    }

    private static void Render(AdjustmentKind kind, IReadOnlyList<double> v, SKImage source, SKCanvas canvas)
    {
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        switch (kind)
        {
            case AdjustmentKind.GaussianBlur:
            case AdjustmentKind.Sharpen:
                var sigma = (float)(kind == AdjustmentKind.GaussianBlur ? v[0] : v[1]) / 2f;
                paint.ImageFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
                break;
            case AdjustmentKind.Improve:
                paint.ColorFilter = Improve(v[0] / 100, v.Skip(1).ToArray());
                break;
            case AdjustmentKind.Temperature:
                paint.ColorFilter = Temperature(v[0] / 100, v[1] / 100);
                break;
            case AdjustmentKind.HueSaturation:
                paint.ColorFilter = HueSaturation(v[0], v[1] / 100, v[2] / 100);
                break;
            case AdjustmentKind.Grayscale:
                paint.ColorFilter = SKColorFilter.CreateColorMatrix(
                [
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0, 0, 0, 1, 0,
                ]);
                break;
            default:
                var table = Table(kind, v);
                paint.ColorFilter = SKColorFilter.CreateTable(Identity, table, table, table);
                break;
        }

        canvas.DrawImage(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), paint);
    }

    /// <summary>Per-channel lookup table for the tone adjustments (input and output are 0–255 unpremultiplied).</summary>
    public static byte[] Table(AdjustmentKind kind, IReadOnlyList<double> v)
    {
        ArgumentNullException.ThrowIfNull(v);
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var x = i / 255.0;
            var y = kind switch
            {
                AdjustmentKind.Invert => 1 - x,
                AdjustmentKind.BrightnessContrast => Contrast(x + (v[0] / 200), v[1] / 100),
                AdjustmentKind.Exposure => Math.Pow(ToSrgb(ToLinear(x) * Math.Pow(2, v[0])), 1 / v[1]),
                AdjustmentKind.Levels => Levels(i, v),

                // Black stays black and what is already light does not burn out.
                AdjustmentKind.BrightenSubject => 1 - Math.Pow(1 - x, 1 + (1.2 * v[0] / 100)),
                _ => x,
            };
            table[i] = (byte)Math.Round(Math.Clamp(y, 0, 1) * 255);
        }

        return table;
    }

    private static byte[] Table(Func<double, double> curve) =>
        [.. Enumerable.Range(0, 256).Select(i => (byte)Math.Round(Math.Clamp(curve(i / 255.0), 0, 1) * 255))];

    /// <summary>Uses the whole range of tones, evens out the light, takes away the colour cast and gives a little more colour.</summary>
    private static SKColorFilter Improve(double strength, double[] measured)
    {
        var (black, white, gamma) = (measured[0], measured[1], measured[2]);
        byte[] Channel(double gain) => Table(x =>
        {
            var y = Math.Pow(Math.Clamp(((x * gain) - black) / (white - black), 0, 1), 1 / gamma);
            return x + ((y - x) * strength);
        });
        using var tone = SKColorFilter.CreateTable(Identity, Channel(measured[3]), Channel(measured[4]), Channel(measured[5]));
        using var color = HueSaturation(0, 0.12 * strength, 0);
        return SKColorFilter.CreateCompose(color, tone);
    }

    /// <summary>Warm is more red and less blue; the tint goes from green to pink. The brightness stays the same.</summary>
    private static SKColorFilter Temperature(double warmth, double tint)
    {
        var (red, green, blue) = (1 + (0.2 * warmth) + (0.06 * tint), 1 - (0.12 * tint), 1 - (0.28 * warmth) + (0.06 * tint));
        var light = (0.2126 * red) + (0.7152 * green) + (0.0722 * blue);
        byte[] Channel(double gain) => Table(x => x * gain / light);
        return SKColorFilter.CreateTable(Identity, Channel(red), Channel(green), Channel(blue));
    }

    private static double Contrast(double x, double amount)
    {
        var k = amount >= 0 ? 1 / Math.Max(1 - (amount * 0.99), 0.01) : 1 + amount;
        return ((x - 0.5) * k) + 0.5;
    }

    private static double Levels(int i, IReadOnlyList<double> v)
    {
        var (inBlack, inWhite, gamma, outBlack, outWhite) = (v[0], Math.Max(v[1], v[0] + 1), v[2], v[3], v[4]);
        var t = Math.Clamp((i - inBlack) / (inWhite - inBlack), 0, 1);
        return (outBlack + (Math.Pow(t, 1 / gamma) * (outWhite - outBlack))) / 255;
    }

    private static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private static double ToSrgb(double c) => c <= 0.0031308 ? c * 12.92 : (1.055 * Math.Pow(Math.Min(c, 1), 1 / 2.4)) - 0.055;

    /// <summary>Hue rotation and saturation (W3C feColorMatrix), then lightness toward black or white.</summary>
    private static SKColorFilter HueSaturation(double hueDegrees, double saturation, double lightness)
    {
        var a = hueDegrees * Math.PI / 180;
        var (cos, sin) = (Math.Cos(a), Math.Sin(a));
        double[] hue =
        [
            0.213 + (cos * 0.787) - (sin * 0.213), 0.715 - (cos * 0.715) - (sin * 0.715), 0.072 - (cos * 0.072) + (sin * 0.928),
            0.213 - (cos * 0.213) + (sin * 0.143), 0.715 + (cos * 0.285) + (sin * 0.140), 0.072 - (cos * 0.072) - (sin * 0.283),
            0.213 - (cos * 0.213) - (sin * 0.787), 0.715 - (cos * 0.715) + (sin * 0.715), 0.072 + (cos * 0.928) + (sin * 0.072),
        ];
        var s = 1 + saturation;
        double[] sat =
        [
            0.213 + (0.787 * s), 0.715 - (0.715 * s), 0.072 - (0.072 * s),
            0.213 - (0.213 * s), 0.715 + (0.285 * s), 0.072 - (0.072 * s),
            0.213 - (0.213 * s), 0.715 - (0.715 * s), 0.072 + (0.928 * s),
        ];
        var m = new double[9];
        for (var r = 0; r < 3; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                m[(r * 3) + c] = (sat[r * 3] * hue[c]) + (sat[(r * 3) + 1] * hue[3 + c]) + (sat[(r * 3) + 2] * hue[6 + c]);
            }
        }

        var scale = lightness < 0 ? 1 + lightness : 1 - lightness;
        var offset = lightness > 0 ? lightness : 0;
        using var color = SKColorFilter.CreateColorMatrix(
        [
            (float)m[0], (float)m[1], (float)m[2], 0, 0,
            (float)m[3], (float)m[4], (float)m[5], 0, 0,
            (float)m[6], (float)m[7], (float)m[8], 0, 0,
            0, 0, 0, 1, 0,
        ]);
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            table[i] = (byte)Math.Round(Math.Clamp((i / 255.0 * scale) + offset, 0, 1) * 255);
        }

        using var light = SKColorFilter.CreateTable(Identity, table, table, table);
        return SKColorFilter.CreateCompose(light, color);
    }

    /// <summary>target currently holds the blurred band: target = source + amount × (source − blurred).</summary>
    private static void Unsharp(PixelBuffer source, PixelBuffer target, PixelRect rect, int y0, int rows, double amount)
    {
        for (var y = y0; y < y0 + rows; y++)
        {
            var s = y * source.Stride;
            var t = ((rect.Y + y) * target.Stride) + (rect.X * 4);
            for (var x = 0; x < rect.Width; x++, s += 4, t += 4)
            {
                var alpha = source.Pixels[s + 3];
                for (var c = 0; c < 3; c++)
                {
                    var original = source.Pixels[s + c];
                    var value = original + (amount * (original - target.Pixels[t + c]));
                    target.Pixels[t + c] = (byte)Math.Clamp(Math.Round(value), 0, alpha);
                }

                target.Pixels[t + 3] = alpha;
            }
        }
    }

    /// <summary>Darkens towards the corners of the whole image, also when only a part of it is being adjusted.</summary>
    private static void Vignette(PixelBuffer source, PixelBuffer target, PixelRect rect, int y0, int rows, double strength, double reach)
    {
        // By the square of the distance to the centre, which is 1 in the corners; 256 levels each, to keep the passage smooth.
        const int Steps = 2048;
        var start = 0.95 - (0.9 * reach);
        var gain = new int[Steps + 1];
        for (var i = 0; i <= Steps; i++)
        {
            var t = Math.Clamp((Math.Sqrt((double)i / Steps) - start) / (1 - start), 0, 1);
            gain[i] = (int)Math.Round(65536 * (1 - (strength * t * t * (3 - (2 * t)))));
        }

        for (var y = y0; y < y0 + rows; y++)
        {
            var dy = ((rect.Y + y + 0.5) / target.Height * 2) - 1;
            var s = y * source.Stride;
            var t = ((rect.Y + y) * target.Stride) + (rect.X * 4);
            for (var x = 0; x < rect.Width; x++, s += 4, t += 4)
            {
                var dx = ((rect.X + x + 0.5) / target.Width * 2) - 1;
                var g = gain[(int)(((dx * dx) + (dy * dy)) * (Steps / 2))];
                for (var c = 0; c < 3; c++)
                {
                    target.Pixels[t + c] = (byte)(((source.Pixels[s + c] * g) + 32768) >> 16);
                }

                target.Pixels[t + 3] = source.Pixels[s + 3];
            }
        }
    }

    private static void BlendThroughMask(PixelBuffer source, PixelBuffer target, PixelRect rect, int y0, int rows, RasterSelection selection)
    {
        for (var y = y0; y < y0 + rows; y++)
        {
            var maskRow = (rect.Y + y) * selection.Width;
            var s = y * source.Stride;
            var t = ((rect.Y + y) * target.Stride) + (rect.X * 4);
            for (var x = 0; x < rect.Width; x++, s += 4, t += 4)
            {
                var m = selection.Mask[maskRow + rect.X + x];
                if (m == 255)
                {
                    continue;
                }

                for (var c = 0; c < 4; c++)
                {
                    target.Pixels[t + c] = (byte)(PixelMath.Mul(target.Pixels[t + c], m) + PixelMath.Mul(source.Pixels[s + c], 255 - m));
                }
            }
        }
    }
}
