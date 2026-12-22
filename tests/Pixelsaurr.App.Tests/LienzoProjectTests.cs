using System.IO.Compression;
using System.Text.Json.Nodes;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Files;
using Pixelsaurr.Core.Migration;
using Pixelsaurr.Core.Projects;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.Tests;

/// <summary>Projects saved by Lienzo 0.1.0, the last version before the app changed its name. The files were written by that program.</summary>
public sealed class LienzoProjectTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pixelsaurr-old-projects-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;
    private readonly MainWindowViewModel _main;

    public LienzoProjectTests()
    {
        Localizer.Instance.SetLanguage("en");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "LienzoProjects")))
        {
            File.Copy(file, PathIn(Path.GetFileName(file)));
        }

        _services = new AppServices(new AppPaths(k => k == "HOME" ? _root : null, isWindows: false), new SkiaRasterCodec(), new FakeAudio().Platform);
        _main = new MainWindowViewModel(_services, _dialogs);
    }

    public void Dispose()
    {
        _services.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private string PathIn(string name) => Path.Combine(_root, name);

    private async Task<T> Open<T>(string name)
        where T : Document
    {
        await _main.OpenPathAsync(PathIn(name));
        Assert.Empty(_dialogs.Messages);
        return Assert.IsType<T>(_main.ActiveDocument!.Document);
    }

    private static string FormatOf(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var stream = zip.GetEntry("manifest.json")!.Open();
        return JsonNode.Parse(stream)!["format"]!.GetValue<string>();
    }

    [Fact]
    public async Task An_old_image_opens_whole()
    {
        var image = await Open<RasterDocument>("image.lienzo");

        Assert.Equal((8, 6), (image.Width, image.Height));
        Assert.Equal(["Background", "Moved"], image.Layers.Select(l => l.Name));
        Assert.Equal((0.5, BlendMode.Multiply), (image.Layers[1].Opacity, image.Layers[1].BlendMode));
        Assert.Equal([10, 20, 30, 255], image.Layers[0].Pixels.Pixels[..4]);
        Assert.Equal((-3, 0, 3, 6), image.Layers[1].Outside.Select(p => (p.X, p.Y, p.Pixels.Width, p.Pixels.Height)).Single());
        Assert.False(image.IsDirty);
    }

    [Fact]
    public async Task An_old_illustration_and_an_old_video_open_whole()
    {
        var drawing = await Open<VectorDocument>("illustration.lienzo");
        var text = Assert.IsType<TextGeometry>(Assert.IsType<VectorShape>(Assert.Single(drawing.LayerAt(0).Children)).Geometry);
        Assert.Equal(("Hello", 40), (text.Text, text.FontSize));

        await _main.OpenPathAsync(PathIn("video.lienzo"));
        var film = Assert.IsType<VideoDocument>(_main.ActiveDocument!.Document);
        var clip = Assert.Single(film.Tracks.Single(t => t.Kind == TrackKind.Audio).Clips);
        Assert.Equal((MediaTime.FromSeconds(1), MediaTime.FromSeconds(2), 0.75), (clip.Start, clip.Duration, clip.Volume));
        Assert.Equal(@"C:\Videos\voice.wav", Assert.Single(film.Media).Path);
    }

    [Fact]
    public async Task Saving_an_old_project_stays_in_its_file_as_Lienzo_wrote_it()
    {
        var image = await Open<RasterDocument>("image.lienzo");
        image.Layers[0].Name = "Renamed";
        image.MarkDirty();

        await _main.SaveCommand.ExecuteAsync(null);

        Assert.Equal(PathIn("image.lienzo"), image.FilePath);
        Assert.Equal("lienzo", FormatOf(PathIn("image.lienzo")));
        Assert.Empty(Directory.GetFiles(_root, "*.pixelsaurr"));
        Assert.Equal("Renamed", Assert.IsType<RasterDocument>(_services.Serializer.Load(PathIn("image.lienzo"), PathIn("embedded"))).Layers[0].Name);
    }

    [Theory]
    [InlineData("copy.pixelsaurr", "copy.pixelsaurr")]
    [InlineData("copy", "copy.pixelsaurr")]
    [InlineData("image.lienzo", "image.pixelsaurr")]
    public async Task Save_as_makes_a_new_file_and_leaves_the_old_one_alone(string chosen, string expected)
    {
        var before = await File.ReadAllBytesAsync(PathIn("image.lienzo"), TestContext.Current.CancellationToken);
        var image = await Open<RasterDocument>("image.lienzo");
        _dialogs.SavePath = PathIn(chosen);

        await _main.SaveAsCommand.ExecuteAsync(null);

        Assert.Equal(PathIn(expected), image.FilePath);
        Assert.Equal("pixelsaurr", FormatOf(PathIn(expected)));
        Assert.Equal(before, await File.ReadAllBytesAsync(PathIn("image.lienzo"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_corrected_name_never_replaces_a_file_without_asking()
    {
        await Open<RasterDocument>("image.lienzo");
        await File.WriteAllTextAsync(PathIn("image.pixelsaurr"), "something else", TestContext.Current.CancellationToken);
        _dialogs.SavePaths.Enqueue(PathIn("image.lienzo"));
        _dialogs.SavePaths.Enqueue(null);

        await _main.SaveAsCommand.ExecuteAsync(null);

        Assert.Equal(["Photo.pixelsaurr", "image.pixelsaurr"], _dialogs.SuggestedNames);
        Assert.Equal("something else", await File.ReadAllTextAsync(PathIn("image.pixelsaurr"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_first_start_recovers_a_project_with_its_recordings()
    {
        var old = _services.Paths.OfLienzo();
        var take = Path.Combine(old.RecordingsDirectory, "p", "voice.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(take)!);
        await File.WriteAllTextAsync(take, "take", TestContext.Current.CancellationToken);
        var film = VideoDocument.CreateBlank("Trip", VideoSettings.Default, "Video", "Audio");
        film.Media.Add(new MediaReference(MediaKind.Audio, take));
        var crashed = new AutosaveStore(old.AutosaveDirectory);
        await crashed.SaveAsync(_services.Serializer, ProjectSerializer.CreateSnapshot(film), null, TestContext.Current.CancellationToken);
        MainWindowViewModelTests.SimulateCrash(crashed);
        _services.Settings.RecentFiles = [take, PathIn("image.lienzo")];

        await _main.CopyLienzoDataAsync(new LienzoData(_services.Paths));
        await _main.RecoverAsync();

        var copy = Path.Combine(_services.Paths.RecordingsDirectory, "p", "voice.wav");
        var recovered = Assert.IsType<VideoDocument>(_main.ActiveDocument!.Document);
        Assert.Equal(copy, Assert.Single(recovered.Media).Path);
        Assert.Equal([copy, PathIn("image.lienzo")], _services.Settings.RecentFiles);
        Assert.Equal("take", await File.ReadAllTextAsync(take, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(crashed.SessionDirectory, "*.json"));
        Assert.False(_main.IsBusy);
        Assert.Empty(_dialogs.Messages);
    }

    [Fact]
    public async Task What_could_not_be_copied_is_told()
    {
        var take = Path.Combine(_services.Paths.OfLienzo().RecordingsDirectory, "voice.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(take)!);
        await using (new FileStream(take, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            await _main.CopyLienzoDataAsync(new LienzoData(_services.Paths));
        }

        Assert.Contains(take, Assert.Single(_dialogs.Messages).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a.pixelsaurr")]
    [InlineData("a.lienzo")]
    [InlineData("A.LIENZO")]
    public void Both_extensions_are_projects(string name) => Assert.Equal(FileCategory.Project, FileTypes.Classify(name));
}
