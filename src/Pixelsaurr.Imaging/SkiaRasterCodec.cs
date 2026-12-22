using System.Runtime.InteropServices;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>PNG encoding of layers through Skia. Layers are BGRA premultiplied, which is Skia's N32 layout on x64.</summary>
public sealed class SkiaRasterCodec : IRasterCodec
{
    private static readonly SKImageInfo Layout = new(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul);

    public byte[] EncodePng(PixelBuffer pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        var info = Layout.WithSize(pixels.Width, pixels.Height);
        var handle = GCHandle.Alloc(pixels.Pixels, GCHandleType.Pinned);
        try
        {
            using var pixmap = new SKPixmap(info, handle.AddrOfPinnedObject(), pixels.Stride);
            using var data = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, zLibLevel: 3))
                ?? throw new InvalidOperationException("PNG encoding failed.");
            return data.ToArray();
        }
        finally
        {
            handle.Free();
        }
    }

    public PixelBuffer DecodePng(byte[] png)
    {
        using var codec = SKCodec.Create(new MemoryStream(png)) ?? throw new InvalidDataException("Not a decodable image.");
        if (codec.EncodedFormat != SKEncodedImageFormat.Png)
        {
            throw new InvalidDataException($"Expected PNG, found {codec.EncodedFormat}.");
        }

        var info = Layout.WithSize(codec.Info.Width, codec.Info.Height);
        var buffer = new PixelBuffer(info.Width, info.Height);
        var handle = GCHandle.Alloc(buffer.Pixels, GCHandleType.Pinned);
        try
        {
            var result = codec.GetPixels(info, handle.AddrOfPinnedObject());
            if (result != SKCodecResult.Success)
            {
                throw new InvalidDataException($"PNG decoding failed: {result}.");
            }
        }
        finally
        {
            handle.Free();
        }

        return buffer;
    }
}
