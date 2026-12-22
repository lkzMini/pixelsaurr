using ImageMagick;
using ImageMagick.Drawing;
using Pixelsaurr.Core.Documents;
using SkiaSharp;

namespace Pixelsaurr.Imaging.Tests;

public sealed class ImportExportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-img-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathOf(string name) => Path.Combine(_dir, name);

    /// <summary>20 × 10: left half red, right half blue, with a semi-transparent strip at the bottom.</summary>
    private static PixelBuffer Sample()
    {
        var buffer = new PixelBuffer(20, 10);
        for (var y = 0; y < 10; y++)
        {
            for (var x = 0; x < 20; x++)
            {
                var i = (y * buffer.Stride) + (x * 4);
                var alpha = y == 9 ? (byte)128 : (byte)255;
                buffer.Pixels[i] = x < 10 ? (byte)0 : PixelMath.Mul(255, alpha);
                buffer.Pixels[i + 2] = x < 10 ? PixelMath.Mul(255, alpha) : (byte)0;
                buffer.Pixels[i + 3] = alpha;
            }
        }

        return buffer;
    }

    private static (int R, int G, int B, int A) At(PixelBuffer b, int x, int y)
    {
        var i = (y * b.Stride) + (x * 4);
        return (b.Pixels[i + 2], b.Pixels[i + 1], b.Pixels[i], b.Pixels[i + 3]);
    }

    [Theory]
    [InlineData(ExportFormat.Png, 0)]
    [InlineData(ExportFormat.Tiff, 0)]
    [InlineData(ExportFormat.Bmp, 0)]
    [InlineData(ExportFormat.Ico, 0)]
    [InlineData(ExportFormat.WebP, 0)]
    [InlineData(ExportFormat.Jpeg, 12)]
    [InlineData(ExportFormat.Avif, 24)]
    public void Export_then_import_round_trips(ExportFormat format, int tolerance)
    {
        var path = PathOf("salida" + ImageFormats.Extension(format));
        ImageExporter.Export(Sample(), null, path, new ExportOptions(format, Quality: 95, Lossless: format == ExportFormat.WebP));

        var result = ImageImporter.Import(path);
        var pixels = Assert.Single(result.Layers).Pixels;

        Assert.Equal((20, 10), (result.Width, result.Height));
        var red = At(pixels, 2, 2);
        var blue = At(pixels, 17, 2);
        Assert.InRange(red.R, 255 - tolerance, 255);
        Assert.InRange(red.B, 0, tolerance);
        Assert.InRange(blue.B, 255 - tolerance, 255);
        Assert.InRange(blue.R, 0, tolerance);
        if (ImageFormats.SupportsAlpha(format))
        {
            Assert.InRange(At(pixels, 2, 9).A, 127 - tolerance, 129 + tolerance);
        }
        else
        {
            Assert.Equal(255, At(pixels, 2, 9).A);
        }
    }

    [Fact]
    public void Jpeg_export_flattens_transparency_onto_white()
    {
        var buffer = new PixelBuffer(8, 8);
        var path = PathOf("blanco.jpg");

        ImageExporter.Export(buffer, null, path, new ExportOptions(ExportFormat.Jpeg));

        Assert.True(At(ImageImporter.Import(path).Layers[0].Pixels, 4, 4).R > 250);
    }

    [Fact]
    public void Exif_orientation_is_applied_and_metadata_kept_or_stripped()
    {
        var source = PathOf("rotada.jpg");
        using (var image = new MagickImage(MagickColors.Red, 20, 10))
        {
            image.Draw(new Drawables().FillColor(MagickColors.Blue).Rectangle(10, 0, 20, 10));
            image.Orientation = Orientation.RightTop;
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            exif.SetValue(ExifTag.Make, "Pixelsaurr");
            image.SetProfile(exif);
            image.Write(source, MagickFormat.Jpeg);
        }

        var result = ImageImporter.Import(source);

        Assert.Equal((10, 20), (result.Width, result.Height));
        Assert.True(At(result.Layers[0].Pixels, 5, 3).R > 200, "orientation 6 puts the left (red) half on top");
        Assert.NotNull(result.Metadata?.Exif);

        var kept = PathOf("with-metadata.jpg");
        var stripped = PathOf("without-metadata.jpg");
        ImageExporter.Export(result.Layers[0].Pixels, result.Metadata, kept, new ExportOptions(ExportFormat.Jpeg, KeepMetadata: true));
        ImageExporter.Export(result.Layers[0].Pixels, result.Metadata, stripped, new ExportOptions(ExportFormat.Jpeg, KeepMetadata: false));

        using var keptImage = new MagickImage(kept);
        Assert.Equal("Pixelsaurr", keptImage.GetExifProfile()?.GetValue(ExifTag.Make)?.Value);
        Assert.Equal((ushort)1, keptImage.GetExifProfile()?.GetValue(ExifTag.Orientation)?.Value);
        using var strippedImage = new MagickImage(stripped);
        Assert.Null(strippedImage.GetExifProfile());
        Assert.Equal((10, 20), ((int)keptImage.Width, (int)keptImage.Height));
    }

    [Fact]
    public void Animated_gif_opens_first_frame_with_warning()
    {
        var path = PathOf("anim.gif");
        using (var frames = new MagickImageCollection())
        {
            frames.Add(new MagickImage(MagickColors.Red, 8, 8));
            frames.Add(new MagickImage(MagickColors.Blue, 8, 8));
            frames.Write(path);
        }

        var result = ImageImporter.Import(path);

        Assert.Contains(ImportWarning.FirstFrameOnly, result.Warnings);
        Assert.True(At(result.Layers[0].Pixels, 4, 4).R > 200);
    }

    [Fact]
    public void Layered_psd_opens_layers_with_names_offsets_and_visibility()
    {
        var path = PathOf("layers.psd");
        using (var collection = new MagickImageCollection())
        {
            // First image = merged composite. It must not be grey, or Magick writes the whole PSD as greyscale.
            collection.Add(new MagickImage(MagickColors.Red, 40, 30));
            var red = new MagickImage(MagickColors.Red, 40, 30) { Label = "Red" };
            var blue = new MagickImage(MagickColors.Blue, 10, 10) { Label = "Blue", Page = new MagickGeometry(5, 8, 10, 10) };
            collection.Add(red);
            collection.Add(blue);
            collection.Write(path, MagickFormat.Psd);
        }

        var result = ImageImporter.Import(path);

        Assert.Equal((40, 30), (result.Width, result.Height));
        Assert.Equal(2, result.Layers.Count);
        var top = result.Layers[^1];
        Assert.Equal("Blue", top.Name);
        Assert.Equal(0, At(top.Pixels, 2, 2).A);
        Assert.True(At(top.Pixels, 7, 10).B > 200);
        Assert.True(At(result.Layers[^2].Pixels, 30, 20).R > 200);
    }

    [Fact]
    public void Psd_layers_keep_their_opacity_and_stay_hidden()
    {
        var path = PathOf("hidden.psd");
        using (var collection = new MagickImageCollection())
        {
            collection.Add(new MagickImage(MagickColors.Red, 40, 30));
            collection.Add(new MagickImage(MagickColors.Red, 40, 30) { Label = "Faded" });
            collection.Add(new MagickImage(MagickColors.Blue, 40, 30) { Label = "Hidden" });
            collection.Write(path, MagickFormat.Psd);
        }

        // Each layer record says "8BIM", blend mode, opacity, clipping and flags (bit 1 = hidden).
        var bytes = File.ReadAllBytes(path);
        var first = bytes.AsSpan().IndexOf("8BIMmron"u8);
        var second = first + 8 + bytes.AsSpan(first + 8).IndexOf("8BIMmron"u8);
        bytes[first + 8] = 51;
        bytes[second + 10] |= 2;
        File.WriteAllBytes(path, bytes);

        var layers = ImageImporter.Import(path).Layers;

        Assert.Equal(("Faded", true, 0.2), (layers[0].Name, layers[0].IsVisible, layers[0].Opacity));
        Assert.Equal(("Hidden", false, 1), (layers[1].Name, layers[1].IsVisible, layers[1].Opacity));
    }

    [Fact]
    public void A_file_cut_short_opens_with_a_notice()
    {
        var path = PathOf("whole.jpg");
        using (var image = new MagickImage("plasma:red-blue", new MagickReadSettings { Width = 400, Height = 300 }))
        {
            image.Write(path, MagickFormat.Jpeg);
        }

        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);

        var result = ImageImporter.Import(path);

        Assert.Equal((400, 300), (result.Width, result.Height));
        Assert.Contains(ImportWarning.Truncated, result.Warnings);
    }

    [Fact]
    public void Svg_is_rasterized_at_the_requested_size()
    {
        var path = PathOf("logo.svg");
        File.WriteAllText(path, """<svg xmlns="http://www.w3.org/2000/svg" width="40" height="20"><rect width="20" height="20" fill="#ff0000"/></svg>""");

        Assert.Equal(new SKSizeI(40, 20), ImageImporter.ProbeSvgSize(path));
        var result = ImageImporter.Import(path, new SKSizeI(400, 200));

        Assert.Equal((400, 200), (result.Width, result.Height));
        Assert.True(At(result.Layers[0].Pixels, 100, 100).R > 250);
        Assert.Equal(0, At(result.Layers[0].Pixels, 300, 100).A);
    }

    [Fact]
    public void Missing_file_reports_file_not_found() =>
        Assert.Equal(ImageError.FileNotFound, Assert.Throws<ImageException>(() => ImageImporter.Import(PathOf("no.png"))).Error);

    [Fact]
    public void Truncated_png_is_corrupt_or_unreadable_not_a_crash()
    {
        var path = PathOf("rota.png");
        ImageExporter.Export(Sample(), null, path, new ExportOptions(ExportFormat.Png));
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..20]);

        var error = Assert.Throws<ImageException>(() => ImageImporter.Import(path)).Error;

        Assert.Contains(error, new[] { ImageError.Corrupt, ImageError.ReadFailed, ImageError.UnsupportedFormat });
    }

    [Fact]
    public void Text_file_with_image_extension_is_rejected_clearly()
    {
        var path = PathOf("falsa.tif");
        File.WriteAllText(path, "this is not an image");

        var error = Assert.Throws<ImageException>(() => ImageImporter.Import(path)).Error;

        Assert.Contains(error, new[] { ImageError.Corrupt, ImageError.ReadFailed, ImageError.UnsupportedFormat });
    }

    [Fact]
    public void Failed_export_leaves_no_temporary_file()
    {
        var folder = PathOf("sub");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "x.png"), "previo");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageExporter.Export(new PixelBuffer(2000, 2000), null, Path.Combine(folder, "x.png"), new ExportOptions(ExportFormat.Png), cancel.Token));

        Assert.Equal("previo", File.ReadAllText(Path.Combine(folder, "x.png")));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Import_can_be_cancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ImageImporter.ImportAsync(PathOf("x.png"), null, cancel.Token));
    }
}
