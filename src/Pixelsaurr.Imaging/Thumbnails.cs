using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>Small pictures of layers and folders, for lists.</summary>
public static class Thumbnails
{
    /// <summary>
    /// What <paramref name="layers"/> have, on a canvas of the given size made to fit in a square. It looks at a few pixels of
    /// each spot, so a photo of 24 megapixels takes as long as a small one.
    /// </summary>
    public static PixelBuffer Draw(IReadOnlyList<LayerState> layers, int width, int height, int side)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var scale = Math.Min(1.0, (double)side / Math.Max(width, height));
        var size = (Width: Math.Max(1, (int)Math.Round(width * scale)), Height: Math.Max(1, (int)Math.Round(height * scale)));
        return Compositor.Flatten([.. layers.Select(l => Shrink(l, width, height, size.Width, size.Height))], size.Width, size.Height);
    }

    private static LayerState Shrink(LayerState state, int width, int height, int toWidth, int toHeight)
    {
        var mask = state.Mask is { } m ? Sample(m, toWidth, toHeight) : null;
        return state is FolderState folder
            ? folder with { Children = [.. folder.Children.Select(c => Shrink(c, width, height, toWidth, toHeight))], Mask = mask, OffsetX = 0, OffsetY = 0 }
            : new LayerState(Sample(state.Pixels, toWidth, toHeight), state.IsVisible, state.Opacity, state.BlendMode, Mask: mask);
    }

    private static PixelBuffer Sample(PixelBuffer source, int width, int height)
    {
        var result = PixelBuffer.Empty(width, height);
        if (source.Painted.IsEmpty)
        {
            return result;
        }

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var sum = (B: 0, G: 0, R: 0, A: 0);
                foreach (var (px, py) in Points(x, y, source.Width, source.Height, width, height))
                {
                    if (source.Painted.Contains(px, py))
                    {
                        var i = (py * source.Stride) + (px * 4);
                        sum = (sum.B + source.Pixels[i], sum.G + source.Pixels[i + 1], sum.R + source.Pixels[i + 2], sum.A + source.Pixels[i + 3]);
                    }
                }

                var o = (y * result.Stride) + (x * 4);
                (result.Pixels[o], result.Pixels[o + 1], result.Pixels[o + 2], result.Pixels[o + 3]) =
                    ((byte)(sum.B / PointCount), (byte)(sum.G / PointCount), (byte)(sum.R / PointCount), (byte)(sum.A / PointCount));
            }
        }

        result.MarkPainted(new PixelRect(0, 0, width, height));
        return result;
    }

    private static LayerMask Sample(LayerMask mask, int width, int height)
    {
        var coverage = new byte[width * height];
        for (var i = 0; i < coverage.Length; i++)
        {
            coverage[i] = (byte)(Points(i % width, i / width, mask.Width, mask.Height, width, height).Sum(p => mask.Coverage[(p.Y * mask.Width) + p.X]) / PointCount);
        }

        return new LayerMask(width, height, coverage);
    }

    private const int PointsPerSide = 4;
    private const int PointCount = PointsPerSide * PointsPerSide;

    private static IEnumerable<(int X, int Y)> Points(int x, int y, int width, int height, int toWidth, int toHeight)
    {
        for (var i = 0; i < PointCount; i++)
        {
            yield return (
                (int)((x + (((i % PointsPerSide) + 0.5) / PointsPerSide)) * width / toWidth),
                (int)((y + (((i / PointsPerSide) + 0.5) / PointsPerSide)) * height / toHeight));
        }
    }
}
