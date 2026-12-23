using System.Globalization;
using ImageMagick;
using Pixelsaurr.Core.Documents;
using SkiaSharp;
using Svg.Skia;

namespace Pixelsaurr.Imaging;

public sealed record ImportedLayer(string? Name, PixelBuffer Pixels, bool IsVisible = true, double Opacity = 1, BlendMode BlendMode = BlendMode.Normal);

/// <param name="Folders">The layers arranged in folders, when the file has any.</param>
public sealed record ImportResult(int Width, int Height, IReadOnlyList<ImportedLayer> Layers, ImageMetadata? Metadata, IReadOnlyList<ImportWarning> Warnings,
    IReadOnlyList<LayerNode>? Folders = null)
{
    /// <summary>The whole picture as one layer.</summary>
    public PixelBuffer Flatten() => Layers is [{ IsVisible: true, Opacity: 1, BlendMode: BlendMode.Normal } only]
        ? only.Pixels
        : Compositor.Flatten(Folders is { } folders ? LayerState.Of(folders) : [.. Layers.Select(l => new LayerState(l.Pixels, l.IsVisible, l.Opacity, l.BlendMode))], Width, Height);

    public RasterDocument ToDocument(string title, string defaultLayerName)
    {
        var document = new RasterDocument(title, Width, Height) { Metadata = Metadata };
        if (Folders is not null)
        {
            document.Arrange(Folders, Width, Height);
            return document;
        }

        for (var i = 0; i < Layers.Count; i++)
        {
            var layer = Layers[i];
            document.Add(new RasterLayer(layer.Name ?? (i == 0 ? defaultLayerName : $"{defaultLayerName} {i + 1}"), layer.Pixels)
            {
                IsVisible = layer.IsVisible,
                Opacity = layer.Opacity,
                BlendMode = layer.BlendMode,
            });
        }

        return document;
    }
}

/// <summary>
/// Opens image files into premultiplied BGRA layers. Common formats go through Skia (fast, no extra native
/// library); everything else, and anything Skia rejects, goes through Magick.NET, loaded on first use.
/// </summary>
public static class ImageImporter
{
    /// <summary>Upper bound so a layer fits in one array and the editor stays usable.</summary>
    public const long MaxPixels = 256L * 1000 * 1000;

    public static Task<ImportResult> ImportAsync(string path, SKSizeI? svgSize = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Import(path, svgSize, cancellationToken), cancellationToken);

    public static ImportResult Import(string path, SKSizeI? svgSize = null, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            throw new ImageException(ImageError.FileNotFound, path);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (ImageFormats.IsSvg(path))
        {
            return ImportSvg(path, svgSize, cancellationToken);
        }

        if (ImageFormats.SkiaDecodable.Contains(Path.GetExtension(path)) && TryImportWithSkia(path, cancellationToken) is { } fast)
        {
            return fast;
        }

        return ImportWithMagick(path, cancellationToken);
    }

    /// <summary>Intrinsic size of an SVG (for the "rasterize at size" dialog).</summary>
    public static SKSizeI ProbeSvgSize(string path)
    {
        using var svg = LoadSvg(path);
        var bounds = svg.Picture!.CullRect;
        return new SKSizeI(Math.Max(1, (int)Math.Ceiling(bounds.Width)), Math.Max(1, (int)Math.Ceiling(bounds.Height)));
    }

    private static ImportResult? TryImportWithSkia(string path, CancellationToken cancellationToken)
    {
        using var codec = SKCodec.Create(path);
        if (codec is null)
        {
            return null;
        }

        var origin = codec.EncodedOrigin;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        CheckSize(info.Width, info.Height);
        var buffer = new PixelBuffer(info.Width, info.Height);
        SKCodecResult result;
        using (var pinned = new PinnedPixels(buffer))
        {
            result = codec.GetPixels(info, pinned.Address, buffer.Stride, new SKCodecOptions(0));
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                return null;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var warnings = new List<ImportWarning>();
        if (codec.FrameCount > 1)
        {
            warnings.Add(ImportWarning.FirstFrameOnly);
        }

        if (result == SKCodecResult.IncompleteInput)
        {
            warnings.Add(ImportWarning.Truncated);
        }

        buffer = RasterTransforms.ApplyOrigin(buffer, origin);
        return new ImportResult(buffer.Width, buffer.Height, [new ImportedLayer(null, buffer)], MetadataReader.Read(path), warnings);
    }

    private static ImageMetadata? Metadata(IMagickImage<byte> image)
    {
        var metadata = new ImageMetadata(image.GetExifProfile()?.ToByteArray(), image.GetXmpProfile()?.ToByteArray());
        return metadata.IsEmpty ? null : metadata;
    }

    private static ImportResult ImportWithMagick(string path, CancellationToken cancellationToken)
    {
        try
        {
            var format = MagickFormatInfo.Create(path)?.Format ?? MagickFormat.Unknown;
            return format is MagickFormat.Psd or MagickFormat.Psb
                ? ImportPsd(path, cancellationToken)
                : ImportSingle(path, cancellationToken);
        }
        catch (MagickMissingDelegateErrorException e)
        {
            throw new ImageException(ImageError.MissingDelegate, DelegateName(path, e), e);
        }
        catch (MagickCorruptImageErrorException e)
        {
            throw new ImageException(ImageError.Corrupt, FirstLine(e.Message), e);
        }
        catch (MagickBlobErrorException e)
        {
            throw new ImageException(ImageError.Corrupt, FirstLine(e.Message), e);
        }
        catch (MagickException e) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken.ToString(), e, cancellationToken);
        }
        catch (MagickException e) when (e.Message.Contains("no decode delegate", StringComparison.OrdinalIgnoreCase)
            || e.Message.Contains("NoDecodeDelegate", StringComparison.OrdinalIgnoreCase))
        {
            throw new ImageException(ImageError.UnsupportedFormat, FirstLine(e.Message), e);
        }
        catch (MagickException e)
        {
            throw new ImageException(ImageError.ReadFailed, FirstLine(e.Message), e);
        }
    }

    private static ImportResult ImportSingle(string path, CancellationToken cancellationToken)
    {
        using var image = new MagickImage();
        image.Progress += (_, e) => e.Cancel = cancellationToken.IsCancellationRequested;
        var settings = new MagickReadSettings { FrameIndex = 0, FrameCount = 1 };
        image.Read(path, settings);
        cancellationToken.ThrowIfCancellationRequested();
        var warnings = new List<ImportWarning>();
        if (FrameCount(path) > 1)
        {
            warnings.Add(ImportWarning.FirstFrameOnly);
        }

        var metadata = Metadata(image);
        image.AutoOrient();
        var buffer = ToBuffer(image);
        return new ImportResult(buffer.Width, buffer.Height, [new ImportedLayer(null, buffer)], metadata, warnings);
    }

    private static int FrameCount(string path)
    {
        try
        {
            using var frames = new MagickImageCollection();
            frames.Ping(path);
            return frames.Count;
        }
        catch (MagickException)
        {
            return 1;
        }
    }

    /// <summary>PSD: image 0 is the merged composite, the rest are layers with page offsets (when Magick exposes them).</summary>
    private static ImportResult ImportPsd(string path, CancellationToken cancellationToken)
    {
        using var images = new MagickImageCollection(path);
        cancellationToken.ThrowIfCancellationRequested();
        var composite = images[0];
        var width = (int)composite.Width;
        var height = (int)composite.Height;
        CheckSize(width, height);
        var metadata = Metadata(composite);
        if (images.Count < 2)
        {
            return new ImportResult(width, height, [new ImportedLayer(null, ToBuffer(composite))], metadata, [ImportWarning.PsdFlattened]);
        }

        var layers = images.Skip(1).Select(layer =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pixels = ToBuffer(layer);
            var page = layer.Page;
            return new ImportedLayer(
                string.IsNullOrWhiteSpace(layer.Label) ? null : layer.Label,
                RasterTransforms.Reframe(pixels, width, height, page.X, page.Y),
                layer.GetArtifact("psd:layer.visible") != "0",
                byte.TryParse(layer.GetArtifact("psd:layer.opacity"), CultureInfo.InvariantCulture, out var opacity) ? opacity / 255.0 : 1,
                BlendFromCompose(layer.Compose));
        }).ToList();
        return new ImportResult(width, height, layers, metadata, [], Arrange(PsdFolders.Read(path), layers, width, height));
    }

    /// <summary>Puts the layers in the folders of the file; null when it has none, or they do not match what Magick.NET read.</summary>
    private static List<LayerNode>? Arrange(IReadOnlyList<PsdRecord>? records, List<ImportedLayer> layers, int width, int height)
    {
        if (records is null || records.All(r => r.Kind == PsdRecordKind.Layer) || records.Count(r => !r.IsEmpty) != layers.Count)
        {
            return null;
        }

        var remaining = new Queue<ImportedLayer>(layers);
        var open = new Stack<List<LayerNode>>([[]]);
        foreach (var record in records)
        {
            var layer = record.IsEmpty ? null : remaining.Dequeue();
            switch (record.Kind)
            {
                case PsdRecordKind.FolderEnd:
                    open.Push([]);
                    break;
                case PsdRecordKind.Folder:
                    if (open.Count < 2)
                    {
                        return null;
                    }

                    var folder = new RasterFolder(record.Name)
                    {
                        IsVisible = record.IsVisible,
                        Opacity = record.Opacity,
                        BlendMode = record.BlendMode,
                        IsCollapsed = record.IsCollapsed,
                        Mask = record.Mask,
                    };
                    var inside = open.Pop();
                    open.Peek().Add(new LayerNode(folder, inside));
                    break;
                default:
                    open.Peek().Add(new LayerNode(new RasterLayer(record.Name, layer?.Pixels ?? PixelBuffer.Empty(width, height))
                    {
                        IsVisible = record.IsVisible,
                        Opacity = record.Opacity,
                        BlendMode = layer?.BlendMode ?? record.BlendMode,
                    }));
                    break;
            }
        }

        return open.Count == 1 ? open.Pop() : null;
    }

    private static BlendMode BlendFromCompose(CompositeOperator compose) => compose switch
    {
        CompositeOperator.Multiply => BlendMode.Multiply,
        CompositeOperator.Screen => BlendMode.Screen,
        CompositeOperator.Overlay => BlendMode.Overlay,
        CompositeOperator.Darken => BlendMode.Darken,
        CompositeOperator.Lighten => BlendMode.Lighten,
        _ => BlendMode.Normal,
    };

    internal static PixelBuffer ToBuffer(IMagickImage<byte> image)
    {
        CheckSize((int)image.Width, (int)image.Height);
        if (image.GetColorProfile() is not null)
        {
            image.TransformColorSpace(ColorProfiles.SRGB);
        }
        else if (image.ColorSpace is not (ColorSpace.sRGB or ColorSpace.RGB))
        {
            image.ColorSpace = ColorSpace.sRGB;
        }

        var bytes = image.ToByteArray(MagickFormat.Bgra);
        PixelMath.Premultiply(bytes);
        return PixelBuffer.CopyOf((int)image.Width, (int)image.Height, bytes);
    }

    private static ImportResult ImportSvg(string path, SKSizeI? requested, CancellationToken cancellationToken)
    {
        using var svg = LoadSvg(path);
        var picture = svg.Picture!;
        var bounds = picture.CullRect;
        var size = requested ?? new SKSizeI(Math.Max(1, (int)Math.Ceiling(bounds.Width)), Math.Max(1, (int)Math.Ceiling(bounds.Height)));
        CheckSize(size.Width, size.Height);
        var buffer = new PixelBuffer(size.Width, size.Height);
        using (var pinned = new PinnedPixels(buffer))
        using (var surface = pinned.CreateSurface())
        {
            surface.Canvas.Scale(size.Width / Math.Max(1, bounds.Width), size.Height / Math.Max(1, bounds.Height));
            surface.Canvas.Translate(-bounds.Left, -bounds.Top);
            surface.Canvas.DrawPicture(picture);
            surface.Flush();
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new ImportResult(size.Width, size.Height, [new ImportedLayer(null, buffer)], null, []);
    }

    private static SKSvg LoadSvg(string path)
    {
        var svg = new SKSvg();
        try
        {
            if (svg.Load(path) is null || svg.Picture is null)
            {
                throw new ImageException(ImageError.Corrupt, Path.GetFileName(path));
            }

            return svg;
        }
        catch (Exception e) when (e is not ImageException)
        {
            svg.Dispose();
            throw new ImageException(ImageError.Corrupt, FirstLine(e.Message), e);
        }
        catch
        {
            svg.Dispose();
            throw;
        }
    }

    private static void CheckSize(int width, int height)
    {
        if ((long)width * height > MaxPixels)
        {
            throw new ImageException(ImageError.TooLarge, $"{width} × {height}");
        }
    }

    private static string DelegateName(string path, MagickException e)
    {
        var extension = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        return $"{extension}: {FirstLine(e.Message)}";
    }

    private static string FirstLine(string message) => message.Split('\n')[0].Trim();
}
