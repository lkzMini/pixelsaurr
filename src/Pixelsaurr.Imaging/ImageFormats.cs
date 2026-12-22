namespace Pixelsaurr.Imaging;

public enum ExportFormat
{
    Png,
    Jpeg,
    WebP,
    Avif,
    Tiff,
    Bmp,
    Ico,
}

public static class ImageFormats
{
    /// <summary>Formats Skia decodes natively (faster than Magick and without loading it).</summary>
    internal static readonly HashSet<string> SkiaDecodable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".png", ".webp", ".bmp", ".gif", ".ico",
    };

    public static string Extension(ExportFormat format) => format switch
    {
        ExportFormat.Png => ".png",
        ExportFormat.Jpeg => ".jpg",
        ExportFormat.WebP => ".webp",
        ExportFormat.Avif => ".avif",
        ExportFormat.Tiff => ".tif",
        ExportFormat.Bmp => ".bmp",
        ExportFormat.Ico => ".ico",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    public static bool SupportsQuality(ExportFormat format) => format is ExportFormat.Jpeg or ExportFormat.WebP or ExportFormat.Avif;

    public static bool SupportsAlpha(ExportFormat format) => format is not ExportFormat.Jpeg;

    public static bool SupportsMetadata(ExportFormat format) => format is not (ExportFormat.Bmp or ExportFormat.Ico);

    public static bool IsSvg(string path) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(path).Equals(".svgz", StringComparison.OrdinalIgnoreCase);
}
