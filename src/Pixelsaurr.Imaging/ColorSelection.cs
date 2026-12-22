using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>Selecting by colour: the magic wand.</summary>
public static class ColorSelection
{
    /// <summary>What looks like the pixel at (<paramref name="x"/>, <paramref name="y"/>), connected to it or anywhere; null outside the image.</summary>
    public static RasterSelection? Similar(PixelBuffer pixels, int x, int y, int tolerance, bool contiguous)
    {
        var (mask, bounds) = RasterOps.FloodRegion(pixels, x, y, tolerance, contiguous);
        return bounds.IsEmpty ? null : Selections.FromMask(Clean(mask, pixels.Width), pixels.Width, pixels.Height);
    }

    /// <summary>Closes the pinholes that the grain of a photo leaves, and smooths the staircase of the edge.</summary>
    internal static byte[] Clean(byte[] mask, int width) => MaskOps.SmoothEdge(MaskOps.Grow(MaskOps.Grow(mask, width, 1), width, -1), width);
}
