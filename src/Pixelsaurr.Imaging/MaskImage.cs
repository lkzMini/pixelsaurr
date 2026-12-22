using System.Runtime.InteropServices;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>A coverage mask to be drawn with a colour.</summary>
public static class MaskImage
{
    /// <summary>An image that uses the mask itself, without copying it. The mask must not change afterwards.</summary>
    public static SKImage Of(byte[] mask, int width, int height)
    {
        var handle = GCHandle.Alloc(mask, GCHandleType.Pinned);
        using var pixmap = new SKPixmap(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul), handle.AddrOfPinnedObject(), width);
        return SKImage.FromPixels(pixmap, (_, _) => handle.Free(), null) ?? throw new InvalidOperationException("Could not use the mask as an image.");
    }
}
