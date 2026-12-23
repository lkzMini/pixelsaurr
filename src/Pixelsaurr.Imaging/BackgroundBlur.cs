using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>
/// The background out of focus, without the subject leaving a halo of its colours around it: only what is background is
/// blurred, and each point is divided by how much of it there was around. It is worked out small, since it has no detail.
/// </summary>
internal sealed class BackgroundBlur : IDisposable
{
    /// <summary>At full strength, how far it reaches as a part of the longest side of the picture.</summary>
    private const double Reach = 0.02;

    /// <summary>In pixels of the small copy: with less than this, the squares it is made of would be seen.</summary>
    private const double SmallSigma = 4;

    private readonly PixelBuffer _source;
    private readonly PixelRect _rect;
    private readonly SKImage _blurred;

    public unsafe BackgroundBlur(PixelBuffer source, SKImage image, PixelRect rect, int longestSide, RasterSelection background, double strength)
    {
        (_source, _rect) = (source, rect);
        var sigma = Math.Max(0.01, strength * Reach * longestSide);
        var shrink = Math.Max(1, sigma / SmallSigma);
        var size = new SKSizeI(Math.Max(1, (int)Math.Round(rect.Width / shrink)), Math.Max(1, (int)Math.Round(rect.Height / shrink)));
        var place = SKRect.Create(size.Width, size.Height);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        using var surface = SKSurface.Create(PinnedPixels.Layout.WithSize(size.Width, size.Height));
        using var blur = SKImageFilter.CreateBlur((float)(sigma / shrink), (float)(sigma / shrink));
        using var filter = new SKPaint { ImageFilter = blur };
        using var only = new SKPaint { BlendMode = SKBlendMode.DstIn };
        fixed (byte* mask = background.Mask)
        {
            var info = new SKImageInfo(rect.Width, rect.Height, SKColorType.Alpha8, SKAlphaType.Premul);
            using var pixels = new SKPixmap(info, (IntPtr)(mask + ((long)rect.Y * background.Width) + rect.X), background.Width);
            using var part = SKImage.FromPixels(pixels);
            surface.Canvas.SaveLayer(filter);
            surface.Canvas.DrawImage(image, place, sampling);
            surface.Canvas.DrawImage(part, place, sampling, only);
            surface.Canvas.Restore();
            surface.Flush();
        }

        _blurred = surface.Snapshot();
    }

    public void Dispose() => _blurred.Dispose();

    /// <summary>Draws some rows, and gives them back the opacity that the picture had there.</summary>
    public void Render(SKCanvas canvas, PixelBuffer target, int y0, int rows)
    {
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        canvas.DrawImage(_blurred, SKRect.Create(_rect.Width, _rect.Height), new SKSamplingOptions(SKFilterMode.Linear), paint);
        canvas.Flush();
        for (var y = y0; y < y0 + rows; y++)
        {
            var s = y * _source.Stride;
            var t = ((_rect.Y + y) * target.Stride) + (_rect.X * 4);
            for (var x = 0; x < _rect.Width; x++, s += 4, t += 4)
            {
                int around = target.Pixels[t + 3], alpha = _source.Pixels[s + 3];
                for (var c = 0; c < 3; c++)
                {
                    target.Pixels[t + c] = around == 0 ? _source.Pixels[s + c] : (byte)Math.Min(alpha, ((target.Pixels[t + c] * alpha) + (around / 2)) / around);
                }

                target.Pixels[t + 3] = (byte)alpha;
            }
        }
    }
}
