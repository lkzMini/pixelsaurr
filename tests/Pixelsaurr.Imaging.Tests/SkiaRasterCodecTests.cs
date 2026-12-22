using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;

namespace Pixelsaurr.Imaging.Tests;

public class SkiaRasterCodecTests
{
    private readonly SkiaRasterCodec _codec = new();

    [Fact]
    public void Png_round_trip_is_lossless_for_opaque_and_transparent_pixels()
    {
        var pixels = new PixelBuffer(3, 2);
        var random = new Random(42);
        for (var i = 0; i < pixels.Pixels.Length; i += 4)
        {
            var alpha = (byte)(i % 8 == 0 ? 255 : 0);
            pixels.Pixels[i] = alpha == 0 ? (byte)0 : (byte)random.Next(256);
            pixels.Pixels[i + 1] = alpha == 0 ? (byte)0 : (byte)random.Next(256);
            pixels.Pixels[i + 2] = alpha == 0 ? (byte)0 : (byte)random.Next(256);
            pixels.Pixels[i + 3] = alpha;
        }

        var decoded = _codec.DecodePng(_codec.EncodePng(pixels));

        Assert.Equal((3, 2), (decoded.Width, decoded.Height));
        Assert.Equal(pixels.Pixels, decoded.Pixels);
    }

    [Fact]
    public void Encoded_data_is_a_png()
    {
        var png = _codec.EncodePng(new PixelBuffer(1, 1));

        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
    }

    [Fact]
    public void Non_png_data_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => _codec.DecodePng("garbage"u8.ToArray()));
    }

    [Fact]
    public async Task Raster_project_round_trip_with_real_png()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pixelsaurr-{Guid.NewGuid():N}.pixelsaurr");
        try
        {
            var serializer = new ProjectSerializer(_codec, "test");
            var document = RasterDocument.CreateBlank("Photo", 64, 48, "Background", (B: 0, G: 128, R: 255, A: 255));

            await serializer.SaveAsync(ProjectSerializer.CreateSnapshot(document), path, TestContext.Current.CancellationToken);
            var loaded = Assert.IsType<RasterDocument>(serializer.Load(path, Path.GetTempPath()));

            Assert.Equal(document.Layers[0].Pixels.Pixels, loaded.Layers[0].Pixels.Pixels);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
