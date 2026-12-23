using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>Turning an image a few degrees and leaving out the empty corners.</summary>
public static class Straightening
{
    private const int BandHeight = 128;

    /// <summary>What stays, in the coordinates of the image: the largest frame of the same proportion that fits in it once turned.</summary>
    public static SKRect Frame(int width, int height, double degrees)
    {
        var angle = Math.Abs(degrees) * Math.PI / 180;
        var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
        var scale = Math.Min(width / ((width * cos) + (height * sin)), height / ((width * sin) + (height * cos)));
        var (w, h) = (Math.Max(1, Math.Floor((width * scale) + 1e-6)), Math.Max(1, Math.Floor((height * scale) + 1e-6)));
        return SKRect.Create((float)((width - w) / 2), (float)((height - h) / 2), (float)w, (float)h);
    }

    /// <summary>How much to turn for the line between two points to be level or upright, whichever it is nearer to.</summary>
    public static double AngleOf(double x0, double y0, double x1, double y1)
    {
        if (Math.Abs(x1 - x0) + Math.Abs(y1 - y0) < 1e-6)
        {
            return 0;
        }

        var angle = Math.Atan2(y1 - y0, x1 - x0) * 180 / Math.PI;
        return (Math.Round(angle / 90) * 90) - angle;
    }

    /// <summary>Where each point of the image goes.</summary>
    public static SKMatrix Matrix(int width, int height, double degrees)
    {
        var frame = Frame(width, height, degrees);
        return SKMatrix.CreateRotationDegrees((float)degrees, width / 2f, height / 2f).PostConcat(SKMatrix.CreateTranslation(-frame.Left, -frame.Top));
    }

    public static RasterLayer Apply(RasterLayer layer, double degrees, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var frame = Frame(layer.Pixels.Width, layer.Pixels.Height, degrees);
        var canvas = new LayerPiece(layer.Pixels, 0, 0, layer.Mask);
        var content = layer.Outside.Count == 0 ? canvas : LayerPieces.Content(layer) ?? canvas;
        var turn = SKMatrix.CreateTranslation(content.X, content.Y)
            .PostConcat(Matrix(layer.Pixels.Width, layer.Pixels.Height, degrees));
        PixelBuffer Turn(PixelBuffer pixels) => Draw(pixels, turn, (int)frame.Width, (int)frame.Height, cancellationToken);
        return layer.WithPixels(Turn(content.Pixels), [], content.Mask is null ? null : LayerMask.FromPixels(Turn(content.Mask.ToPixels())));
    }

    private static PixelBuffer Draw(PixelBuffer source, SKMatrix matrix, int width, int height, CancellationToken cancellationToken)
    {
        var result = new PixelBuffer(width, height);
        using var input = new PinnedPixels(source);
        using var image = input.CreateImage();
        using var output = new PinnedPixels(result);
        Parallel.For(0, (height + BandHeight - 1) / BandHeight, new ParallelOptions { CancellationToken = cancellationToken }, band =>
        {
            var y = band * BandHeight;
            var info = PinnedPixels.Layout.WithSize(width, Math.Min(BandHeight, height - y));
            using var surface = SKSurface.Create(info, output.Address + (y * result.Stride), result.Stride);
            surface.Canvas.Translate(0, -y);
            surface.Canvas.Concat(matrix);
            surface.Canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKCubicResampler.CatmullRom));
            surface.Flush();
        });
        return result;
    }
}
