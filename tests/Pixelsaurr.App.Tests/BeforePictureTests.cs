using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using SkiaSharp;

namespace Pixelsaurr.App.Tests;

public class BeforePictureTests
{
    [Theory]
    [InlineData(255)]
    [InlineData(128)]
    public async Task It_is_the_image_when_opened_whatever_is_done_later(byte alpha)
    {
        var document = RasterDocument.CreateBlank("t", 60, 40, "b", (30, 120, 200, alpha));
        var before = new BeforePicture(document);
        document.Layers[0].Pixels.Fill(0, 0, 0, 255);
        using var picture = await before.OpenAsync();
        using var bitmap = SKBitmap.FromImage(picture);
        var color = bitmap.GetPixel(30, 20);
        Assert.Equal((60, 40, alpha), (picture!.Width, picture.Height, color.Alpha));
        Assert.InRange(color.Red, 196, 204);
        Assert.InRange(color.Blue, 26, 34);
    }

    [Fact]
    public void An_image_that_started_empty_has_no_before()
    {
        var blank = new RasterDocumentViewModel(RasterDocument.CreateBlank("t", 20, 20, "b", null), Path.GetTempPath(), new FakeDialogs());
        var photo = RasterDocument.CreateBlank("t", 20, 20, "b", null);
        photo.SourceFile = "photo.jpg";
        Assert.False(blank.HasBefore);
        Assert.True(new RasterDocumentViewModel(photo, Path.GetTempPath(), new FakeDialogs()).HasBefore);
    }
}
