using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Files;

namespace Pixelsaurr.Core.Tests;

public class DocumentTests
{
    [Fact]
    public void Dirty_follows_history_and_save()
    {
        var document = VideoDocument.CreateBlank("V", VideoSettings.Default, "V1", "A1");
        var changes = new List<string?>();
        document.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        document.History.Execute(new InsertItemCommand<Track>(document.Tracks, 2, new Track(TrackKind.Audio, "A2"), "add track"));
        Assert.True(document.IsDirty);
        Assert.Contains(nameof(Document.IsDirty), changes);

        document.MarkSaved("/tmp/v.pixelsaurr");
        Assert.False(document.IsDirty);
        Assert.Equal("/tmp/v.pixelsaurr", document.FilePath);
    }

    [Fact]
    public void Recovered_document_is_dirty_until_saved()
    {
        var document = new VectorDocument("V", Artboard.Presets[0]);

        document.MarkDirty();
        Assert.True(document.IsDirty);

        document.MarkSaved("/tmp/x.pixelsaurr");
        Assert.False(document.IsDirty);
    }

    [Fact]
    public void Blank_raster_fills_background_premultiplied()
    {
        var document = RasterDocument.CreateBlank("R", 2, 1, "Background", (B: 200, G: 100, R: 50, A: 128));

        var pixels = document.Layers[0].Pixels.Pixels;
        Assert.Equal([100, 50, 25, 128], pixels[..4]);
    }

    [Fact]
    public void Pixel_buffer_rejects_wrong_size()
    {
        Assert.Throws<ArgumentException>(() => new PixelBuffer(2, 2, new byte[15]));
    }

    [Theory]
    [InlineData("#FF000080", 255, 0, 0, 128)]
    [InlineData("#00ff00", 0, 255, 0, 255)]
    public void Color_hex_round_trip(string hex, byte r, byte g, byte b, byte a)
    {
        var color = RgbaColor.FromHex(hex);

        Assert.Equal(new RgbaColor(r, g, b, a), color);
        Assert.Equal(color, RgbaColor.FromHex(color.ToHex()));
    }

    [Theory]
    [InlineData("photo.JPG", FileCategory.RasterImage)]
    [InlineData("scan.heic", FileCategory.RasterImage)]
    [InlineData("raw.CR2", FileCategory.RasterImage)]
    [InlineData("logo.svg", FileCategory.VectorImage)]
    [InlineData("clip.mkv", FileCategory.Video)]
    [InlineData("voz.flac", FileCategory.Audio)]
    [InlineData("project.pixelsaurr", FileCategory.Project)]
    [InlineData("notes.txt", FileCategory.Unknown)]
    [InlineData("no-extension", FileCategory.Unknown)]
    public void Classifies_files_by_extension(string path, FileCategory expected)
    {
        Assert.Equal(expected, FileTypes.Classify(path));
    }
}
