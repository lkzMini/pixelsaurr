using ImageMagick;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Imaging;

/// <param name="Quality">1–100, for JPEG, WebP and AVIF.</param>
/// <param name="Lossless">WebP only.</param>
/// <param name="KeepMetadata">Writes the EXIF/XMP read from the source file; otherwise strips everything. Pixels are always sRGB, so no ICC is written.</param>
public sealed record ExportOptions(ExportFormat Format, int Quality = 90, bool Lossless = false, bool KeepMetadata = true);

/// <summary>Writes a flattened image with Magick.NET, atomically (temporary file, then rename).</summary>
public static class ImageExporter
{
    /// <summary>Largest side of an ICO image; bigger images are scaled down to fit.</summary>
    public const int MaxIconSize = 256;

    public static Task ExportAsync(PixelBuffer image, ImageMetadata? metadata, string path, ExportOptions options, CancellationToken cancellationToken = default) =>
        Task.Run(() => Export(image, metadata, path, options, cancellationToken), cancellationToken);

    public static void Export(PixelBuffer image, ImageMetadata? metadata, string path, ExportOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(options);
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var straight = (byte[])image.Pixels.Clone();
            PixelMath.Unpremultiply(straight);
            using var magick = new MagickImage(straight, new PixelReadSettings((uint)image.Width, (uint)image.Height, StorageType.Char, PixelMapping.BGRA));
            magick.Progress += (_, e) => e.Cancel = cancellationToken.IsCancellationRequested;
            Configure(magick, options);
            ApplyMetadata(magick, metadata, options);
            cancellationToken.ThrowIfCancellationRequested();
            magick.Write(temporary, ToMagick(options.Format));
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        catch (MagickException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (MagickMissingDelegateErrorException e)
        {
            throw new ImageException(ImageError.MissingDelegate, $"{options.Format}: {e.Message.Split('\n')[0]}", e);
        }
        catch (MagickException e)
        {
            throw new ImageException(ImageError.WriteFailed, e.Message.Split('\n')[0], e);
        }
        catch (IOException e)
        {
            throw new ImageException(ImageError.WriteFailed, e.Message, e);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new ImageException(ImageError.WriteFailed, e.Message, e);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static MagickFormat ToMagick(ExportFormat format) => format switch
    {
        ExportFormat.Png => MagickFormat.Png32,
        ExportFormat.Jpeg => MagickFormat.Jpeg,
        ExportFormat.WebP => MagickFormat.WebP,
        ExportFormat.Avif => MagickFormat.Avif,
        ExportFormat.Tiff => MagickFormat.Tiff,
        ExportFormat.Bmp => MagickFormat.Bmp,
        ExportFormat.Ico => MagickFormat.Ico,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    private static void Configure(MagickImage image, ExportOptions options)
    {
        var quality = (uint)Math.Clamp(options.Quality, 1, 100);
        switch (options.Format)
        {
            case ExportFormat.Jpeg:
                image.BackgroundColor = MagickColors.White;
                image.Alpha(AlphaAction.Remove);
                image.Quality = quality;
                break;
            case ExportFormat.WebP:
                image.Quality = options.Lossless ? 100 : quality;
                image.Settings.SetDefine(MagickFormat.WebP, "lossless", options.Lossless);
                break;
            case ExportFormat.Avif:
                image.Quality = quality;
                break;
            case ExportFormat.Png:
                image.Settings.SetDefine(MagickFormat.Png, "compression-level", "6");
                break;
            case ExportFormat.Tiff:
                image.Settings.Compression = CompressionMethod.Zip;
                break;
            case ExportFormat.Ico when image.Width > MaxIconSize || image.Height > MaxIconSize:
                image.Resize(new MagickGeometry(MaxIconSize, MaxIconSize));
                break;
            default:
                break;
        }
    }

    private static void ApplyMetadata(MagickImage image, ImageMetadata? metadata, ExportOptions options)
    {
        image.Strip();
        if (!options.KeepMetadata || metadata is null || !ImageFormats.SupportsMetadata(options.Format))
        {
            return;
        }

        if (metadata.Exif is { } exif)
        {
            var profile = new ExifProfile(exif);
            // Pixels are stored upright, so the orientation tag must not rotate them again.
            profile.SetValue(ExifTag.Orientation, (ushort)1);
            profile.RemoveThumbnail();
            image.SetProfile(profile);
            image.Orientation = Orientation.TopLeft;
        }

        if (metadata.Xmp is { } xmp)
        {
            image.SetProfile(new XmpProfile(xmp));
        }
    }
}
