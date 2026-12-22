using Pixelsaurr.Core.Documents;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.Services;

/// <summary>
/// The image as it was when it was opened, to compare with. It is kept compressed (a few megabytes for a 24 MP photo)
/// and is only opened while it is being looked at.
/// </summary>
public sealed class BeforePicture
{
    private const int Quality = 92;

    private readonly Task<byte[]> _file;

    public BeforePicture(RasterDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var (width, height) = (document.Width, document.Height);

        // Copied now, because the layers can be painted on while it is being compressed.
        var picture = Compositor.Flatten([.. document.Layers.Select(LayerState.Of)], width, height);
        _file = Task.Run(() => Compress(picture));
    }

    public Task<SKImage?> OpenAsync() => Task.Run(async () =>
    {
        using var bitmap = SKBitmap.Decode(await _file);
        bitmap?.SetImmutable();
        return bitmap is null ? null : SKImage.FromBitmap(bitmap);
    });

    private static byte[] Compress(PixelBuffer picture)
    {
        using var pinned = new PinnedPixels(picture);
        using var image = pinned.CreateImage();
        using var pixels = image.PeekPixels();
        using var data = IsOpaque(picture)
            ? pixels.Encode(new SKJpegEncoderOptions(Quality, SKJpegEncoderDownsample.Downsample444, SKJpegEncoderAlphaOption.Ignore))
            : pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1));
        return data?.ToArray() ?? throw new InvalidOperationException("Could not compress the picture.");
    }

    private static bool IsOpaque(PixelBuffer picture)
    {
        for (var i = 3; i < picture.Pixels.Length; i += 4)
        {
            if (picture.Pixels[i] != 255)
            {
                return false;
            }
        }

        return true;
    }
}
