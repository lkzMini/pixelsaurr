using System.Buffers.Binary;
using System.Text;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging.Tests;

/// <summary>Folders on the screen, in thumbnails and in PSD files.</summary>
public sealed class FolderTests : IDisposable
{
    private const int Width = 8;
    private const int Height = 4;

    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-folders-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static RasterLayer Plain(string name, byte r, byte g, byte b, byte a = 255)
    {
        var pixels = new PixelBuffer(Width, Height);
        pixels.Fill(b, g, r, a);
        return new RasterLayer(name, pixels);
    }

    private static (int R, int G, int B, int A) At(PixelBuffer buffer, int x, int y)
    {
        var i = (y * buffer.Stride) + (x * 4);
        return (buffer.Pixels[i + 2], buffer.Pixels[i + 1], buffer.Pixels[i], buffer.Pixels[i + 3]);
    }

    private static PixelBuffer Seen(params LayerNode[] tree)
    {
        var states = LayerState.Of(tree);
        var flat = Compositor.Flatten(states, Width, Height);
        using var cache = new CompositeTileCache();
        cache.SetLayers(states, Width, Height);
        cache.WhenIdleAsync().GetAwaiter().GetResult();
        using var shown = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(Width, Height, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Premul));
        using (var canvas = new SkiaSharp.SKCanvas(shown))
        {
            cache.Draw(canvas, new PixelRect(0, 0, Width, Height), SkiaSharp.SKSamplingOptions.Default);
        }

        Assert.Equal(flat.Pixels, shown.Bytes);
        return flat;
    }

    private static void Near(int expected, int actual) => Assert.InRange(actual, expected - 1, expected + 1);

    [Fact]
    public void A_folder_as_it_comes_changes_nothing()
    {
        LayerNode below = new(Plain("Below", 200, 100, 50)), above = new(new RasterLayer("Above", Plain("", 100, 150, 250).Pixels) { BlendMode = BlendMode.Multiply });
        Assert.Equal(Seen(below, above).Pixels, Seen(below, new LayerNode(new RasterFolder("Folder"), [above])).Pixels);
    }

    [Fact]
    public void The_opacity_of_a_folder_is_for_all_it_has_as_one()
    {
        LayerNode[] inside = [new(Plain("Red", 255, 0, 0)), new(Plain("Blue", 0, 0, 255))];
        var seen = At(Seen(new LayerNode(Plain("White", 255, 255, 255)), new LayerNode(new RasterFolder("Folder") { Opacity = 0.5 }, inside)), 2, 2);

        // Half blue over white: the red under the blue does not show.
        Near(127, seen.R);
        Near(127, seen.G);
        Assert.Equal((255, 255), (seen.B, seen.A));
    }

    [Fact]
    public void A_faded_folder_is_half_way_between_seeing_it_and_not()
    {
        var multiply = Plain("Shade", 100, 150, 250);
        multiply.BlendMode = BlendMode.Multiply;
        LayerNode below = new(Plain("Below", 200, 100, 50));
        var folder = new RasterFolder("Folder");
        var all = At(Seen(below, new LayerNode(folder, [new LayerNode(multiply)])), 1, 1);
        folder.Opacity = 0.5;
        var half = At(Seen(below, new LayerNode(folder, [new LayerNode(multiply)])), 1, 1);

        Near((200 + all.R) / 2, half.R);
        Near((100 + all.G) / 2, half.G);
        Near((50 + all.B) / 2, half.B);
    }

    [Fact]
    public void What_a_folder_hides_is_hidden_of_all_it_has()
    {
        var mask = LayerMask.Filled(Width, Height, 255);
        mask.Coverage[(2 * Width) + 3] = 0;
        var folder = new RasterFolder("Folder") { Mask = mask };
        var seen = Seen(new LayerNode(Plain("White", 255, 255, 255)), new LayerNode(folder, [new LayerNode(Plain("Red", 255, 0, 0)), new LayerNode(Plain("Blue", 0, 0, 255))]));

        Assert.Equal((255, 255, 255, 255), At(seen, 3, 2));
        Assert.Equal((0, 0, 255, 255), At(seen, 4, 2));
    }

    [Fact]
    public void A_hidden_folder_hides_what_it_has_and_a_blend_mode_is_for_the_whole()
    {
        LayerNode white = new(Plain("Below", 200, 100, 50)), red = new(Plain("Red", 100, 150, 250));
        Assert.Equal((200, 100, 50, 255), At(Seen(white, new LayerNode(new RasterFolder("Folder") { IsVisible = false }, [red])), 0, 0));

        var seen = At(Seen(white, new LayerNode(new RasterFolder("Folder") { BlendMode = BlendMode.Multiply }, [new LayerNode(Plain("Under", 9, 9, 9)), red])), 0, 0);
        Near(78, seen.R);
        Near(59, seen.G);
        Near(49, seen.B);
    }

    [Fact]
    public void A_thumbnail_is_what_the_layer_has_made_small()
    {
        var layer = Plain("Half", 255, 0, 0);
        for (var y = 0; y < Height; y++)
        {
            layer.Pixels.Pixels.AsSpan(y * layer.Pixels.Stride, Width * 2).Clear();
        }

        var small = Thumbnails.Draw([LayerState.Of(layer)], Width, Height, 4);

        Assert.Equal((4, 2), (small.Width, small.Height));
        Assert.Equal((0, 0, 0, 0), At(small, 1, 1));
        Assert.Equal((255, 0, 0, 255), At(small, 2, 1));
    }

    [Fact]
    public void A_psd_keeps_its_folders()
    {
        var path = Path.Combine(_dir, "folders.psd");
        File.WriteAllBytes(path, Psd.Write(Width, Height,
        [
            new("Background", 200, 200, 200),
            Psd.Record.End,
            new("Hill", 0, 255, 0),
            Psd.Record.End,
            new("Árbol", 255, 0, 0) { Opacity = 128 },
            new("Nothing", 0, 0, 0) { IsEmpty = true },
            new("Plants") { Divider = 2, IsHidden = true },
            new("Land") { Divider = 1, Opacity = 51, Blend = "mul ", HiddenColumns = 3 },
            new("Text", 0, 0, 255),
        ]));

        var document = ImageImporter.Import(path).ToDocument("PSD", "Background");

        Assert.Equal("Background Land(Hill Plants(Árbol Nothing)) Text", Show(document.Tree));
        var land = Assert.IsType<RasterFolder>(document.Tree[1].Item);
        var plants = Assert.IsType<RasterFolder>(document.Tree[1].Children[1].Item);
        Assert.Equal((0.2, BlendMode.Multiply, true, false), (land.Opacity, land.BlendMode, land.IsVisible, land.IsCollapsed));
        Assert.Equal((false, true), (plants.IsVisible, plants.IsCollapsed));
        Assert.Equal([0, 0, 0, 255], land.Mask!.Coverage[..4]);
        Assert.Equal(128 / 255.0, document.Layers[2].Opacity, 3);
        Assert.Equal((0, 255, 0, 255), At(document.Layers[1].Pixels, 2, 2));
        Assert.True(document.Layers[3].Pixels.Painted.IsEmpty);
    }

    [Fact]
    public void A_psd_that_is_cut_still_opens_or_says_so()
    {
        var bytes = Psd.Write(Width, Height, [new("Background", 200, 200, 200), Psd.Record.End, new("Hill", 0, 255, 0), new("Land") { Divider = 1 }]);
        for (var length = 30; length < bytes.Length; length += 37)
        {
            var path = Path.Combine(_dir, $"cut{length}.psd");
            File.WriteAllBytes(path, bytes[..length]);
            try
            {
                Assert.NotEmpty(ImageImporter.Import(path).ToDocument("PSD", "Background").Layers);
            }
            catch (ImageException)
            {
            }
        }
    }

    private static string Show(IReadOnlyList<LayerNode> tree) =>
        string.Join(" ", tree.Select(n => n.IsFolder ? $"{n.Item.Name}({Show(n.Children)})" : n.Item.Name));

    /// <summary>Writes a small PSD the way the format is documented, folders included, which Magick.NET does not do.</summary>
    private static class Psd
    {
        public sealed record Record(string Name, byte R = 0, byte G = 0, byte B = 0)
        {
            public static Record End => new("</Layer group>") { Divider = 3 };

            /// <summary>0 a layer, 1 an open folder, 2 a folded one, 3 where a folder ends.</summary>
            public int Divider { get; init; }

            public byte Opacity { get; init; } = 255;

            public string Blend { get; init; } = "norm";

            public bool IsHidden { get; init; }

            public bool IsEmpty { get; init; }

            public int HiddenColumns { get; init; }
        }

        public static byte[] Write(int width, int height, Record[] records)
        {
            using var layers = new MemoryStream();
            U16(layers, records.Length);
            foreach (var record in records)
            {
                var hasPixels = record.Divider == 0 && !record.IsEmpty;
                foreach (var edge in hasPixels ? new[] { 0, 0, height, width } : [0, 0, 0, 0])
                {
                    U32(layers, edge);
                }

                var size = hasPixels ? 2 + (width * height) : 2;
                List<int> channels = [-1, 0, 1, 2, .. record.HiddenColumns > 0 ? [-2] : Array.Empty<int>()];
                U16(layers, channels.Count);
                foreach (var id in channels)
                {
                    U16(layers, id);
                    U32(layers, id == -2 ? 2 + (record.HiddenColumns * height) : size);
                }

                Text(layers, "8BIM" + (record.Divider is 1 or 2 && record.Blend == "norm" ? "pass" : record.Blend));
                layers.Write([record.Opacity, 0, (byte)(record.IsHidden ? 2 : 0), 0]);

                using var extra = new MemoryStream();
                if (record.HiddenColumns > 0)
                {
                    U32(extra, 20);
                    foreach (var edge in new[] { 0, 0, height, record.HiddenColumns })
                    {
                        U32(extra, edge);
                    }

                    extra.Write([255, 0, 0, 0]);
                }
                else
                {
                    U32(extra, 0);
                }

                U32(extra, 0);
                extra.Write([1, (byte)'x', 0, 0]);
                Text(extra, "8BIMluni");
                var name = Encoding.BigEndianUnicode.GetBytes(record.Name);
                var padded = (name.Length + 3) / 4 * 4;
                U32(extra, 4 + padded);
                U32(extra, record.Name.Length);
                extra.Write(name);
                extra.Write(new byte[padded - name.Length]);
                if (record.Divider > 0)
                {
                    Text(extra, "8BIMlsct");
                    U32(extra, 12);
                    U32(extra, record.Divider);
                    Text(extra, "8BIM" + (record.Blend == "norm" ? "pass" : record.Blend));
                }

                U32(layers, (int)extra.Length);
                extra.WriteTo(layers);
            }

            foreach (var record in records)
            {
                foreach (var value in new[] { (byte)255, record.R, record.G, record.B })
                {
                    U16(layers, 0);
                    if (record.Divider == 0 && !record.IsEmpty)
                    {
                        layers.Write(Enumerable.Repeat(value, width * height).ToArray());
                    }
                }

                if (record.HiddenColumns > 0)
                {
                    U16(layers, 0);
                    layers.Write(new byte[record.HiddenColumns * height]);
                }
            }

            if (layers.Length % 2 != 0)
            {
                layers.WriteByte(0);
            }

            using var file = new MemoryStream();
            Text(file, "8BPS");
            U16(file, 1);
            file.Write(new byte[6]);
            U16(file, 3);
            U32(file, height);
            U32(file, width);
            U16(file, 8);
            U16(file, 3);
            U32(file, 0);
            U32(file, 0);
            U32(file, (int)layers.Length + 8);
            U32(file, (int)layers.Length);
            layers.WriteTo(file);
            U32(file, 0);
            U16(file, 0);
            file.Write(Enumerable.Repeat((byte)90, width * height * 3).ToArray());
            return file.ToArray();
        }

        private static void Text(Stream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text));

        private static void U16(Stream stream, int value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteInt16BigEndian(bytes, (short)value);
            stream.Write(bytes);
        }

        private static void U32(Stream stream, int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            stream.Write(bytes);
        }
    }
}
