using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>Selecting by colour: the magic wand, and a first guess of what the background is.</summary>
public static class ColorSelection
{
    /// <summary>What looks like the pixel at (<paramref name="x"/>, <paramref name="y"/>), connected to it or anywhere; null outside the image.</summary>
    public static RasterSelection? Similar(PixelBuffer pixels, int x, int y, int tolerance, bool contiguous)
    {
        var (mask, bounds) = RasterOps.FloodRegion(pixels, x, y, tolerance, contiguous);
        return bounds.IsEmpty ? null : Finish(mask, pixels.Width, pixels.Height);
    }

    /// <summary>
    /// What is probably the background: the colours that fill the top and the sides of the picture, from the edges
    /// inwards. The bottom edge does not say which colours they are, because that is where people and things stand.
    /// Null when the edges have no colour in common.
    /// </summary>
    public static RasterSelection? Background(PixelBuffer pixels, int tolerance)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        var (width, height) = (pixels.Width, pixels.Height);
        var colors = EdgeColors(pixels, tolerance);
        if (colors.Length == 0)
        {
            return null;
        }

        var seeds = Enumerable.Range(0, width).SelectMany(x => (IEnumerable<(int, int)>)[(x, 0), (x, height - 1)])
            .Concat(Enumerable.Range(0, height).SelectMany(y => (IEnumerable<(int, int)>)[(0, y), (width - 1, y)]));
        var (mask, bounds) = FloodFill.Run(width, height, new SimilarTo(pixels.Pixels, colors, tolerance), seeds, contiguous: true);
        return bounds.IsEmpty ? null : Finish(mask, width, height);
    }

    private static uint[] EdgeColors(PixelBuffer pixels, int tolerance)
    {
        const int MostColors = 6;
        const double LeastShare = 0.06;
        var (width, height) = (pixels.Width, pixels.Height);
        var edge = Enumerable.Range(0, width)
            .Concat(Enumerable.Range(0, height * 2 / 3).SelectMany(y => (IEnumerable<int>)[y * width, (y * width) + width - 1]))
            .Select(i => BitConverter.ToUInt32(pixels.Pixels, i * 4)).ToList();
        var least = edge.Count * LeastShare;
        var colors = new List<uint>();
        while (colors.Count < MostColors && edge.Count > 0)
        {
            var common = edge.GroupBy(c => c & 0xF0F0F0F0).MaxBy(g => g.Count())!;
            var color = Average(common);
            var alike = new SimilarTo([.. edge.SelectMany(BitConverter.GetBytes)], [color], tolerance);
            var rest = edge.Where((_, i) => !alike.Matches(i)).ToList();
            if (edge.Count - rest.Count < least)
            {
                break;
            }

            colors.Add(color);
            edge = rest;
        }

        AddShades(colors, edge, tolerance);
        return [.. colors];
    }

    /// <summary>A sky or a wall changes little by little: takes the shades that are left between or next to those found.</summary>
    private static void AddShades(List<uint> colors, List<uint> edge, int tolerance)
    {
        const int MostShades = 8;
        for (var i = 0; i < MostShades && colors.Count > 0 && edge.Count > 0; i++)
        {
            var near = new SimilarTo([.. edge.SelectMany(BitConverter.GetBytes)], [.. colors], Math.Min(255, tolerance * 3 / 2));
            var next = edge.Where((_, at) => near.Matches(at)).GroupBy(c => c & 0xF8F8F8F8).MaxBy(g => g.Count());
            if (next is null)
            {
                return;
            }

            var color = Average(next);
            colors.Add(color);
            var alike = new SimilarTo([.. edge.SelectMany(BitConverter.GetBytes)], [color], tolerance);
            edge = [.. edge.Where((_, at) => !alike.Matches(at))];
        }
    }

    private static uint Average(IEnumerable<uint> colors)
    {
        long b = 0, g = 0, r = 0, a = 0, count = 0;
        foreach (var c in colors)
        {
            (b, g, r, a, count) = (b + (c & 0xFF), g + ((c >> 8) & 0xFF), r + ((c >> 16) & 0xFF), a + (c >> 24), count + 1);
        }

        return (uint)(b / count) | ((uint)(g / count) << 8) | ((uint)(r / count) << 16) | ((uint)(a / count) << 24);
    }

    /// <summary>Closes the pinholes that the grain of a photo leaves, and smooths the staircase of the edge.</summary>
    private static RasterSelection? Finish(byte[] mask, int width, int height) =>
        Selections.FromMask(MaskOps.SmoothEdge(MaskOps.Grow(MaskOps.Grow(mask, width, 1), width, -1), width), width, height);
}
