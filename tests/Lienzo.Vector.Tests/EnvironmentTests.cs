using SkiaSharp;
using Svg.Skia;

namespace Lienzo.Vector.Tests;

public class EnvironmentTests
{
    private const string Svg =
        """<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><rect width="10" height="10" fill="#00ff00"/></svg>""";

    [Fact]
    public void SvgSkia_renders_with_the_pinned_skiasharp()
    {
        using var svg = new SKSvg();
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Svg));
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
