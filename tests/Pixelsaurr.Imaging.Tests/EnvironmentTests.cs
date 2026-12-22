using ImageMagick;
using SkiaSharp;
using Svg.Skia;

namespace Pixelsaurr.Imaging.Tests;

public class EnvironmentTests
{
    [Theory]
    [InlineData(MagickFormat.Jpeg)]
    [InlineData(MagickFormat.Png)]
    [InlineData(MagickFormat.WebP)]
    [InlineData(MagickFormat.Gif)]
    [InlineData(MagickFormat.Bmp)]
    [InlineData(MagickFormat.Tiff)]
    [InlineData(MagickFormat.Heic)]
    [InlineData(MagickFormat.Avif)]
    [InlineData(MagickFormat.Ico)]
    [InlineData(MagickFormat.Psd)]
    [InlineData(MagickFormat.Svg)]
    [InlineData(MagickFormat.Dng)]
    [InlineData(MagickFormat.Cr2)]
    [InlineData(MagickFormat.Nef)]
    public void Magick_can_read_spec_open_formats(MagickFormat format)
    {
        var info = MagickFormatInfo.Create(format);

        Assert.NotNull(info);
        Assert.True(info.SupportsReading, $"{format} cannot be read");
    }

    [Theory]
    [InlineData(MagickFormat.Png)]
    [InlineData(MagickFormat.Jpeg)]
    [InlineData(MagickFormat.WebP)]
    [InlineData(MagickFormat.Avif)]
    [InlineData(MagickFormat.Tiff)]
    [InlineData(MagickFormat.Bmp)]
    [InlineData(MagickFormat.Ico)]
    public void Magick_can_write_spec_export_formats(MagickFormat format)
    {
        var info = MagickFormatInfo.Create(format);

        Assert.NotNull(info);
        Assert.True(info.SupportsWriting, $"{format} cannot be written");
    }

    [Fact]
    public void Magick_png_round_trip_decodes_in_skia()
    {
        using var image = new MagickImage(new MagickColor("#FF8000"), 4, 3);
        var png = image.ToByteArray(MagickFormat.Png);

        using var bitmap = SKBitmap.Decode(png);

        Assert.Equal(4, bitmap.Width);
        Assert.Equal(3, bitmap.Height);
        Assert.Equal(new SKColor(0xFF, 0x80, 0x00), bitmap.GetPixel(1, 1));
    }

    [Fact]
    public void SvgSkia_renders_with_the_pinned_skiasharp()
    {
        const string svgText = """<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><rect width="10" height="10" fill="#00ff00"/></svg>""";
        using var svg = new SKSvg();
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svgText));
        var picture = svg.Load(stream);
        Assert.NotNull(picture);

        using var bitmap = new SKBitmap(10, 10);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.DrawPicture(picture);
        }

        Assert.Equal(SKColors.Lime, bitmap.GetPixel(5, 5));
    }
}
