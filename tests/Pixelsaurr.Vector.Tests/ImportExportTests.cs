using System.Text;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector.Tests;

public sealed class ImportExportTests
{
    private static readonly string Family = SKTypeface.Default.FamilyName;

    private readonly VectorDocument _document = VectorDocument.CreateBlank("V", Artboard.Presets[2], "Layer 1");

    private VectorShape Add(ShapeGeometry geometry, ShapeStyle style, Matrix2D transform, VectorGroup? parent = null)
    {
        var shape = new VectorShape("s", geometry, style) { Transform = transform };
        (parent ?? _document.LayerAt(0)).Children.Add(shape);
        return shape;
    }

    private static PathGeometry Wave() => new(
    [
        new PathFigure(
        [
            new PathNode(new Point2(0, 50), new Point2(0, 50), new Point2(40, -20), NodeKind.Corner),
            new PathNode(new Point2(100, 50), new Point2(60, 120), new Point2(140, -20), NodeKind.Smooth),
            new PathNode(new Point2(200, 50), new Point2(160, 120), new Point2(200, 50)),
        ], IsClosed: false),
    ]);

    private void BuildRichScene()
    {
        var gradient = new ShapeStyle(LinearGradientPaint.Between(new RgbaColor(255, 0, 0), new RgbaColor(0, 0, 255), 45), StrokeStyle.Solid(RgbaColor.Black, 3) with { Dash = [6, 3], Cap = StrokeCap.Round, Join = StrokeJoin.Bevel });
        Add(new RectangleGeometry(120, 80, 12), gradient, Matrix2D.Rotation(20) * Matrix2D.Translation(100, 100));
        Add(new EllipseGeometry(90, 50), new ShapeStyle(RadialGradientPaint.Between(RgbaColor.White, new RgbaColor(0, 128, 0, 200)), null), Matrix2D.Scale(1.5, 0.75) * Matrix2D.Translation(400, 120));
        Add(new LineGeometry(new Point2(0, 0), new Point2(150, 40)), new ShapeStyle(null, StrokeStyle.Solid(new RgbaColor(10, 20, 30), 2)), Matrix2D.Translation(50, 400));
        Add(new PolygonGeometry(5, 60, IsStar: true, InnerRatio: 0.45), new ShapeStyle(new SolidPaint(new RgbaColor(250, 200, 0)), null), Matrix2D.Translation(700, 200));
        Add(Wave(), new ShapeStyle(null, StrokeStyle.Solid(RgbaColor.Black, 4)), Matrix2D.Translation(300, 500));
        var group = new VectorGroup("Group") { Transform = Matrix2D.Rotation(-15, new Point2(600, 600)), Opacity = 0.8 };
        _document.LayerAt(0).Children.Add(group);
        Add(new RectangleGeometry(60, 60), new ShapeStyle(new SolidPaint(new RgbaColor(200, 50, 50)), null), Matrix2D.Translation(560, 560), group);
        Add(new EllipseGeometry(40, 40), new ShapeStyle(new SolidPaint(new RgbaColor(50, 50, 200, 128)), null), Matrix2D.Translation(640, 580), group);
        Add(new TextGeometry("Hello\nPixelsaurr", Family, 36, Bold: true, Alignment: TextAlignment.Center), new ShapeStyle(new SolidPaint(new RgbaColor(30, 30, 30)), null), Matrix2D.Translation(540, 900));
    }

    private static SvgImport RoundTrip(VectorDocument document, VectorExportOptions? options = null)
    {
        using var stream = new MemoryStream();
        VectorExport.Export(document, VectorExportFormat.Svg, options ?? new VectorExportOptions(), stream);
        stream.Position = 0;
        return SvgImporter.Load(stream);
    }

    private static VectorDocument Into(SvgImport import)
    {
        var document = VectorDocument.CreateBlank("R", new Artboard("custom", import.Width, import.Height), "Layer");
        foreach (var node in import.Nodes)
        {
            document.LayerAt(0).Children.Add(node);
        }

        foreach (var (id, bytes) in import.Images)
        {
            document.Images[id] = bytes;
        }

        return document;
    }

    /// <summary>Same world bounds and the same inside/outside answer on a grid of sample points.</summary>
    private static void AssertSameGeometry(VectorShape expected, VectorShape actual, double tolerance = 0.05)
    {
        using var a = SceneQuery.WorldPath(expected);
        using var b = SceneQuery.WorldPath(actual);
        var ba = a.TightBounds;
        var bb = b.TightBounds;
        Assert.InRange(Math.Abs(ba.Left - bb.Left), 0, tolerance);
        Assert.InRange(Math.Abs(ba.Top - bb.Top), 0, tolerance);
        Assert.InRange(Math.Abs(ba.Right - bb.Right), 0, tolerance);
        Assert.InRange(Math.Abs(ba.Bottom - bb.Bottom), 0, tolerance);
        if (!expected.Geometry.CanFill)
        {
            return;
        }

        var mismatches = 0;
        const int N = 24;
        for (var i = 0; i < N; i++)
        {
            for (var j = 0; j < N; j++)
            {
                var x = (float)(ba.Left + ((i + 0.5) * ba.Width / N));
                var y = (float)(ba.Top + ((j + 0.5) * ba.Height / N));
                if (a.Contains(x, y) != b.Contains(x, y))
                {
                    mismatches++;
                }
            }
        }

        Assert.True(mismatches <= N * N / 100, $"{mismatches} of {N * N} sample points differ");
    }

    private static void AssertSamePaint(VectorPaint? expected, VectorPaint? actual)
    {
        Assert.Equal(expected?.GetType(), actual?.GetType());
        if (expected is GradientPaint a && actual is GradientPaint b)
        {
            Assert.Equal(a.Stops.Select(s => s.Color), b.Stops.Select(s => s.Color));
            Assert.Equal(a.Stops.Select(s => Math.Round(s.Offset, 5)), b.Stops.Select(s => Math.Round(s.Offset, 5)));
        }

        switch (expected, actual)
        {
            case (LinearGradientPaint l1, LinearGradientPaint l2):
                Assert.True(Point2.Distance(l1.Start, l2.Start) < 1e-5 && Point2.Distance(l1.End, l2.End) < 1e-5);
                break;
            case (RadialGradientPaint r1, RadialGradientPaint r2):
                Assert.True(Point2.Distance(r1.Center, r2.Center) < 1e-5 && Math.Abs(r1.Radius - r2.Radius) < 1e-5);
                break;
            default:
                Assert.Equal(expected, actual);
                break;
        }
    }

    [Fact]
    public void Svg_round_trip_keeps_geometry_styles_groups_and_text()
    {
        BuildRichScene();
        var import = RoundTrip(_document);
        Assert.Empty(import.Warnings);
        Assert.Equal(1080, import.Width, 3);
        var original = _document.LayerAt(0).Descendants().OfType<VectorShape>().ToList();
        var back = Into(import).AllNodes().OfType<VectorShape>().ToList();
        Assert.Equal(original.Count, back.Count);
        for (var i = 0; i < original.Count; i++)
        {
            AssertSameGeometry(original[i], back[i]);
        }

        Assert.Equal(original.Select(s => s.Style.Fill?.GetType()), back.Select(s => s.Style.Fill?.GetType()));
        var rect = back[0];
        Assert.IsType<RectangleGeometry>(rect.Geometry);
        Assert.Equal(12, ((RectangleGeometry)rect.Geometry).CornerRadius, 3);
        Assert.Equal(original[0].Style.Stroke, rect.Style.Stroke);
        AssertSamePaint(original[0].Style.Fill, rect.Style.Fill);
        AssertSamePaint(original[1].Style.Fill, back[1].Style.Fill);
        Assert.True(original[0].Transform.NearlyEquals(rect.Transform, 1e-3));

        var group = Into(import).AllNodes().OfType<VectorGroup>().Single(g => g.Children.Count == 2);
        Assert.Equal(0.8, group.Opacity, 3);
        var text = Assert.IsType<TextGeometry>(back[^1].Geometry);
        Assert.Equal("Hello\nPixelsaurr", text.Text);
        Assert.True(text.Bold);
        Assert.Equal(TextAlignment.Center, text.Alignment);
        Assert.Equal(36, text.FontSize, 3);
    }

    [Fact]
    public void Svg_export_writes_text_as_text_or_as_outlines_on_request()
    {
        Add(new TextGeometry("Hello", Family, 24), new ShapeStyle(new SolidPaint(RgbaColor.Black), null), Matrix2D.Translation(10, 50));
        using var asText = new MemoryStream();
        VectorExport.Export(_document, VectorExportFormat.Svg, new VectorExportOptions(), asText);
        var svg = Encoding.UTF8.GetString(asText.ToArray());
        Assert.Contains("<text", svg, StringComparison.Ordinal);
        Assert.Contains(">Hello</tspan>", svg, StringComparison.Ordinal);

        using var asPaths = new MemoryStream();
        VectorExport.Export(_document, VectorExportFormat.Svg, new VectorExportOptions(TextAsPaths: true), asPaths);
        var outlined = Encoding.UTF8.GetString(asPaths.ToArray());
        Assert.DoesNotContain("<text", outlined, StringComparison.Ordinal);
        Assert.Contains("<path", outlined, StringComparison.Ordinal);
    }

    [Fact]
    public void Selection_only_export_fits_the_page_to_the_selection()
    {
        Add(new RectangleGeometry(100, 100), ShapeStyle.Default, Matrix2D.Translation(10, 10));
        var picked = Add(new EllipseGeometry(50, 30), new ShapeStyle(new SolidPaint(RgbaColor.Black), StrokeStyle.Solid(RgbaColor.Black, 4)), Matrix2D.Translation(500, 600));
        var options = new VectorExportOptions(Selection: [picked]);
        Assert.Equal(new Rect2(498, 598, 54, 34), VectorExport.Area(_document, options));
        var import = RoundTrip(_document, options);
        Assert.Single(Into(import).AllNodes().OfType<VectorShape>());
        Assert.Equal(54, import.Width, 3);
    }

    [Fact]
    public void Pdf_embeds_the_font_unless_text_is_converted_to_paths()
    {
        Add(new TextGeometry("Pixelsaurr PDF", Family, 30), new ShapeStyle(new SolidPaint(RgbaColor.Black), null), Matrix2D.Translation(40, 80));
        Add(new EllipseGeometry(100, 60), ShapeStyle.Default, Matrix2D.Translation(40, 200));
        static string Pdf(VectorDocument document, bool textAsPaths)
        {
            using var stream = new MemoryStream();
            VectorExport.Export(document, VectorExportFormat.Pdf, new VectorExportOptions(TextAsPaths: textAsPaths), stream);
            return Encoding.Latin1.GetString(stream.ToArray());
        }

        var withFont = Pdf(_document, false);
        Assert.StartsWith("%PDF-", withFont, StringComparison.Ordinal);
        Assert.Contains("/FontFile", withFont, StringComparison.Ordinal);
        Assert.Contains("/MediaBox [0 0 1080 1080]", withFont, StringComparison.Ordinal);
        Assert.DoesNotContain("/FontFile", Pdf(_document, true), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(0.5)]
    public void Png_export_is_scaled_and_draws_the_scene(double scale)
    {
        Add(new RectangleGeometry(100, 100), new ShapeStyle(new SolidPaint(new RgbaColor(255, 0, 0)), null), Matrix2D.Translation(100, 100));
        using var image = VectorExport.Rasterize(_document, new VectorExportOptions(Scale: scale));
        Assert.Equal((int)Math.Ceiling(1080 * scale), image.Width);
        using var bitmap = SKBitmap.FromImage(image);
        Assert.Equal(new SKColor(255, 0, 0), bitmap.GetPixel((int)(150 * scale), (int)(150 * scale)));
        Assert.Equal(SKColors.White, bitmap.GetPixel((int)(50 * scale), (int)(50 * scale)));
    }

    [Fact]
    public void Png_selection_export_can_be_transparent()
    {
        var shape = Add(new EllipseGeometry(20, 20), new ShapeStyle(new SolidPaint(RgbaColor.Black), null), Matrix2D.Translation(300, 300));
        using var image = VectorExport.Rasterize(_document, new VectorExportOptions(Selection: [shape], Scale: 2, TransparentBackground: true));
        Assert.Equal(40, image.Width);
        using var bitmap = SKBitmap.FromImage(image);
        Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
        Assert.Equal(255, bitmap.GetPixel(20, 20).Alpha);
    }

    [Fact]
    public void Foreign_svg_with_css_units_use_and_gradients_is_read()
    {
        const string Svg = """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100mm" height="50mm" viewBox="0 0 100 50">
              <style>.st0{fill:#00ff00;stroke:red;stroke-width:2} #big { opacity: .5 }</style>
              <defs>
                <linearGradient id="g" x1="0%" y1="0%" x2="100%" y2="0%"><stop offset="0" stop-color="white"/><stop offset="100%" style="stop-color:rgb(0,0,255)"/></linearGradient>
                <circle id="dot" r="5" fill="url(#g)"/>
              </defs>
              <g transform="translate(10 5) scale(2)">
                <rect class="st0" x="1" y="2" width="10" height="4"/>
                <use xlink:href="#dot" x="20" y="10"/>
              </g>
              <circle id="big" cx="80" cy="25" r="10" fill="navy" filter="url(#none)"/>
              <path d="M0 0 Q 50 50 100 0" fill="none" stroke="black"/>
            </svg>
            """;
        var import = SvgImporter.Load(new MemoryStream(Encoding.UTF8.GetBytes(Svg)));
        Assert.Equal(100 * 72 / 25.4, import.Width, 3);
        var document = Into(import);
        var shapes = document.AllNodes().OfType<VectorShape>().ToList();
        Assert.Equal(4, shapes.Count);
        var rect = shapes[0];
        Assert.Equal(new SolidPaint(new RgbaColor(0, 255, 0)), rect.Style.Fill);
        Assert.Equal(new SolidPaint(new RgbaColor(255, 0, 0)), rect.Style.Stroke!.Paint);
        var k = 72 / 25.4;
        var bounds = SceneQuery.WorldBounds(rect)!.Value;
        Assert.Equal((10 + 2) * k, bounds.X, 3);
        Assert.Equal(20 * k, bounds.Width, 3);
        var dot = SceneQuery.WorldBounds(shapes[1])!.Value;
        Assert.Equal((10 + (2 * 15)) * k, dot.X, 3);
        Assert.IsType<LinearGradientPaint>(shapes[1].Style.Fill);
        Assert.Equal(0.5, shapes[2].Opacity, 3);
        Assert.Contains("filter", import.Warnings);
        Assert.True(PathConversion.CurveSegments((PathGeometry)shapes[3].Geometry) > 0);
    }

    [Fact]
    public void Embedded_images_survive_the_svg_round_trip()
    {
        using var bitmap = new SKBitmap(4, 3);
        bitmap.Erase(SKColors.Orange);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        _document.Images["img"] = data.ToArray();
        Add(new ImageGeometry("img", 40, 30), new ShapeStyle(null, null), Matrix2D.Translation(5, 5));
        var import = RoundTrip(_document);
        var image = Assert.IsType<ImageGeometry>(Into(import).AllNodes().OfType<VectorShape>().Single().Geometry);
        Assert.Equal(40, image.Width);
        Assert.Equal(_document.Images["img"], import.Images[image.ImageId]);
    }

    [Theory]
    [InlineData("#abc", 0xAA, 0xBB, 0xCC, 255)]
    [InlineData("rgba(10, 20, 30, 0.5)", 10, 20, 30, 128)]
    [InlineData("rgb(100%,0%,50%)", 255, 0, 128, 255)]
    [InlineData("cornflowerblue", 100, 149, 237, 255)]
    public void Svg_colors_are_parsed(string value, byte r, byte g, byte b, byte a) =>
        Assert.Equal(new RgbaColor(r, g, b, a), SvgImporter.Color(value));

    [Fact]
    public void Svg_transform_lists_apply_right_to_left()
    {
        var m = SvgImporter.ParseTransform("translate(10,0) scale(2)");
        Assert.Equal(new Point2(12, 0), m.Transform(new Point2(1, 0)));
        var r = SvgImporter.ParseTransform("rotate(90 10 10)");
        var p = r.Transform(new Point2(20, 10));
        Assert.Equal(10, p.X, 6);
        Assert.Equal(20, p.Y, 6);
    }

    [Fact]
    public void Invalid_svg_fails_with_a_clear_message()
    {
        var error = Assert.Throws<InvalidDataException>(() => SvgImporter.Load(new MemoryStream(Encoding.UTF8.GetBytes("<html/>"))));
        Assert.Contains("<svg>", error.Message, StringComparison.Ordinal);
    }
}
