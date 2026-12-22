using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

public enum VectorExportFormat
{
    Svg,
    Pdf,
    Png,
}

/// <summary>What to export and how.</summary>
/// <param name="Selection">When set, only these nodes are exported and the page fits them; otherwise the artboard.</param>
/// <param name="TextAsPaths">Text becomes glyph outlines (no font needed to open the file).</param>
/// <param name="Scale">PNG pixels per document unit (1 = @1x, 2 = @2x).</param>
/// <param name="TransparentBackground">PNG only: leave the background transparent instead of white.</param>
public sealed record VectorExportOptions(
    IReadOnlyCollection<VectorNode>? Selection = null,
    bool TextAsPaths = false,
    double Scale = 1,
    bool TransparentBackground = false);

/// <summary>Exports an illustration to SVG, PDF or PNG.</summary>
public static class VectorExport
{
    /// <summary>Largest PNG side; bigger requests are refused instead of exhausting memory.</summary>
    public const int MaxPixelSide = 16384;

    public static void Export(VectorDocument document, VectorExportFormat format, VectorExportOptions options, Stream output)
    {
        switch (format)
        {
            case VectorExportFormat.Svg:
                SvgExporter.Write(document, options, output);
                break;
            case VectorExportFormat.Pdf:
                WritePdf(document, options, output);
                break;
            default:
                WritePng(document, options, output);
                break;
        }
    }

    /// <summary>The exported area: the artboard, or the selection's bounds including half the widest stroke.</summary>
    public static Rect2 Area(VectorDocument document, VectorExportOptions options)
    {
        if (options.Selection is not { Count: > 0 } selection)
        {
            return new Rect2(0, 0, document.Artboard.Width, document.Artboard.Height);
        }

        var bounds = SceneQuery.SelectionBounds(selection) ?? Rect2.Empty;
        var stroke = selection.SelectMany(n => n is VectorGroup g ? g.Descendants() : [n]).OfType<VectorShape>()
            .Select(s => (s.Style.Stroke?.Width ?? 0) * s.WorldTransform.UniformScale).DefaultIfEmpty(0).Max();
        return bounds.Inflate(Math.Ceiling(stroke / 2));
    }

    public static (int Width, int Height) PixelSize(VectorDocument document, VectorExportOptions options)
    {
        var area = Area(document, options);
        return (Math.Max(1, (int)Math.Ceiling(area.Width * options.Scale)), Math.Max(1, (int)Math.Ceiling(area.Height * options.Scale)));
    }

    internal static SceneRenderer Renderer(VectorDocument document, VectorExportOptions options) => new(document)
    {
        Only = options.Selection is { Count: > 0 } selection ? selection.ToHashSet() : null,
        TextAsPaths = options.TextAsPaths,
    };

    private static void WritePdf(VectorDocument document, VectorExportOptions options, Stream output)
    {
        var area = Area(document, options);
        using var pdf = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata
        {
            Title = document.Title,
            Creator = "Pixelsaurr",
            Producer = "Pixelsaurr",
            RasterDpi = 300,
        });
        var canvas = pdf.BeginPage((float)area.Width, (float)area.Height);
        canvas.Translate((float)-area.X, (float)-area.Y);
        Renderer(document, options).Draw(canvas);
        pdf.EndPage();
        pdf.Close();
    }

    private static void WritePng(VectorDocument document, VectorExportOptions options, Stream output)
    {
        using var image = Rasterize(document, options);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        data.SaveTo(output);
    }

    /// <summary>Renders the export area at <see cref="VectorExportOptions.Scale"/> (PNG export and tests).</summary>
    public static SKImage Rasterize(VectorDocument document, VectorExportOptions options)
    {
        var area = Area(document, options);
        var (width, height) = PixelSize(document, options);
        if (width > MaxPixelSide || height > MaxPixelSide)
        {
            throw new InvalidOperationException($"The image would be {width} × {height} px; the limit is {MaxPixelSide} px per side.");
        }

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException($"Could not allocate a {width} × {height} px image.");
        var canvas = surface.Canvas;
        canvas.Clear(options.TransparentBackground ? SKColors.Transparent : SKColors.White);
        canvas.Scale((float)options.Scale);
        canvas.Translate((float)-area.X, (float)-area.Y);
        Renderer(document, options).Draw(canvas);
        return surface.Snapshot();
    }
}
