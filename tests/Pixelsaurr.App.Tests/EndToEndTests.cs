using System.Diagnostics;
using Avalonia.Input;
using Avalonia.Media;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using Pixelsaurr.Media;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Export;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Playback;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.Tests;

/// <summary>
/// A whole job in each editor, through the same commands as the buttons: create, edit, save, close, open again and
/// export. What is opened has to be what was saved, and the exported file has to be what was on the screen.
/// </summary>
public sealed class EndToEndTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pixelsaurr-end-to-end-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;
    private readonly MainWindowViewModel _main;
    private readonly string _photo;

    public EndToEndTests()
    {
        Localizer.Instance.SetLanguage("en");
        var environment = new Dictionary<string, string> { ["HOME"] = _root };
        _services = new AppServices(new AppPaths(k => environment.GetValueOrDefault(k), isWindows: false), new SkiaRasterCodec(), new FakeAudio().Platform);
        _main = new MainWindowViewModel(_services, _dialogs);
        _photo = Path.Combine(_root, "photo.png");
        var pixels = new PixelBuffer(160, 120);
        for (var i = 0; i < pixels.Pixels.Length; i += 4)
        {
            var (x, y) = (i / 4 % 160, i / 4 / 160);
            (pixels.Pixels[i], pixels.Pixels[i + 1], pixels.Pixels[i + 2], pixels.Pixels[i + 3]) = ((byte)(x + 40), (byte)(y * 2), (byte)(200 - x), 255);
        }

        ImageExporter.Export(pixels, null, _photo, new ExportOptions(Imaging.ExportFormat.Png));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var document in _main.Tabs.OfType<DocumentViewModel>())
        {
            document.Close();
        }

        _services.Dispose();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 250)
            {
                // Windows keeps the clip open while a background thumbnail finishes.
                Thread.Sleep(20);
            }
        }
    }

    private static void Drag(ICanvasInputHandler canvas, double x0, double y0, double x1, double y1)
    {
        canvas.PointerPressed(new CanvasPointer(x0, y0, false, KeyModifiers.None, 1));
        canvas.PointerMoved(new CanvasPointer((x0 + x1) / 2, (y0 + y1) / 2, false, KeyModifiers.None, 0), true);
        canvas.PointerMoved(new CanvasPointer(x1, y1, false, KeyModifiers.None, 0), true);
        canvas.PointerReleased(new CanvasPointer(x1, y1, false, KeyModifiers.None, 0));
    }

    /// <summary>Saves, closes and opens the project again, without being asked anything on the way.</summary>
    private async Task<T> SaveCloseAndReopen<T>(string name)
        where T : DocumentViewModel
    {
        _dialogs.SavePath = Path.Combine(_root, name + ".pixelsaurr");
        await _main.SaveCommand.ExecuteAsync(null);
        await _main.CloseTabCommand.ExecuteAsync(null);
        Assert.Empty(_main.Documents);
        Assert.Equal(0, _dialogs.SaveChangesQuestions);

        await _main.OpenPathAsync(_dialogs.SavePath);
        var reopened = Assert.IsType<T>(_main.ActiveDocument);
        Assert.False(reopened.Document.IsDirty);
        Assert.Empty(_dialogs.Messages);
        return reopened;
    }

    private static byte[] Flat(RasterDocument document) =>
        Compositor.Flatten([.. document.Layers.Select(LayerState.Of)], document.Width, document.Height).Pixels;

    [Fact]
    public async Task An_edited_photo_comes_back_the_same_and_is_exported_as_seen()
    {
        await _main.OpenPathAsync(_photo);
        var viewModel = Assert.IsType<RasterDocumentViewModel>(_main.ActiveDocument);
        var document = (RasterDocument)viewModel.Document;

        _dialogs.DialogAnswers[typeof(AdjustmentViewModel)] = vm =>
        {
            ((AdjustmentViewModel)vm).Parameters[0].Value = 25;
            return ((AdjustmentViewModel)vm).Values;
        };
        var untouched = Flat(document);
        await viewModel.AdjustCommand.ExecuteAsync(AdjustmentKind.BrightnessContrast);
        Assert.NotEqual(untouched, Flat(document));

        viewModel.StartToolCommand.Execute(RasterToolKind.Crop);
        Drag(viewModel, 0, 0, 40, 20);
        viewModel.ApplyCropCommand.Execute(null);
        while (viewModel.IsBusy)
        {
            await Task.Delay(5, Token);
        }

        Assert.Equal((120, 100), (document.Width, document.Height));
        await viewModel.RotateClockwiseCommand.ExecuteAsync(null);

        viewModel.AddLayerCommand.Execute(null);
        viewModel.SelectedTool = viewModel.Tools.First(t => t.Kind == RasterToolKind.Brush);
        viewModel.Foreground = Colors.Yellow;
        Drag(viewModel, 10, 60, 90, 60);
        viewModel.SelectedLayer!.Opacity = 0.6;
        viewModel.SelectedLayer.BlendMode = BlendMode.Multiply;
        _dialogs.DialogAnswers[typeof(TextToolViewModel)] = vm => new TextRequest("Hi", ((TextToolViewModel)vm).FontFamily, 24, true, false, Colors.White);
        await viewModel.AddTextAsync(10, 10);
        _dialogs.Pictures = [_photo];
        await viewModel.AddPictureCommand.ExecuteAsync(null);
        viewModel.ToggleVisibleCommand.Execute(viewModel.SelectedLayer);

        var layers = document.Layers.Select(l => (l.Name, l.IsVisible, l.Opacity, l.BlendMode)).ToArray();
        var pixels = document.Layers.Select(l => l.Pixels.Pixels.ToArray()).ToArray();
        var seen = Flat(document);
        Assert.Equal(4, layers.Length);

        viewModel = await SaveCloseAndReopen<RasterDocumentViewModel>("photo");
        document = (RasterDocument)viewModel.Document;
        Assert.Equal((100, 120), (document.Width, document.Height));
        Assert.Equal(layers, document.Layers.Select(l => (l.Name, l.IsVisible, l.Opacity, l.BlendMode)));
        Assert.All(document.Layers.Zip(pixels), p => Assert.Equal(p.Second, p.First.Pixels.Pixels));
        Assert.Equal(seen, Flat(document));

        foreach (var (format, tolerance) in new[] { (Imaging.ExportFormat.Png, 0), (Imaging.ExportFormat.Tiff, 0), (Imaging.ExportFormat.Jpeg, 6) })
        {
            _dialogs.DialogAnswers[typeof(ExportImageViewModel)] = _ => new ExportOptions(format, Quality: 95);
            _dialogs.ExportPath = Path.Combine(_root, "final" + ImageFormats.Extension(format));
            await viewModel.ExportCommand.ExecuteAsync(null);

            var exported = ImageImporter.Import(_dialogs.ExportPath, cancellationToken: Token);
            Assert.Equal((100, 120), (exported.Width, exported.Height));
            Assert.InRange(Difference(seen, exported.Layers[0].Pixels.Pixels), 0, tolerance);
        }

        Assert.Empty(_dialogs.Messages);
    }

    private static double Difference(byte[] expected, byte[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        return expected.Zip(actual).Average(p => (double)Math.Abs(p.First - p.Second));
    }

    private static byte[] Look(VectorDocument document)
    {
        using var image = VectorExport.Rasterize(document, new VectorExportOptions());
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.Bytes;
    }

    [Fact]
    public async Task An_illustration_comes_back_the_same_and_is_exported_as_seen()
    {
        _dialogs.NewDocument = VectorDocument.CreateBlank("Poster", new Artboard("Custom", 300, 200), "Layer 1");
        await _main.NewIllustrationCommand.ExecuteAsync(null);
        var viewModel = Assert.IsType<VectorDocumentViewModel>(_main.ActiveDocument);
        var document = (VectorDocument)viewModel.Document;

        foreach (var (kind, x, y) in new[] { (VectorToolKind.Rectangle, 20, 20), (VectorToolKind.Ellipse, 60, 40), (VectorToolKind.Polygon, 200, 100) })
        {
            viewModel.SelectedTool = viewModel.Tools.First(t => t.Kind == kind);
            Drag(viewModel, x, y, x + 80, y + 70);
        }

        var shapes = document.LayerAt(0).Children.ToArray();
        Assert.Equal(3, shapes.Length);
        viewModel.SetSelection([shapes[0], shapes[1]]);
        viewModel.CombineCommand.Execute(BooleanKind.Subtract);
        document.LayerAt(0).Children.Add(new VectorShape("Words", new TextGeometry("Hi", "Inter", 30)) { Transform = Matrix2D.Translation(150, 30) });
        document.NotifySceneChanged();
        _dialogs.Pictures = [_photo];
        await viewModel.AddPictureCommand.ExecuteAsync(null);
        viewModel.DuplicateCommand.Execute(null);
        viewModel.GroupCommand.Execute(null);

        var tree = Describe(document.LayerAt(0));
        var seen = Look(document);

        viewModel = await SaveCloseAndReopen<VectorDocumentViewModel>("poster");
        document = (VectorDocument)viewModel.Document;
        Assert.Equal(tree, Describe(document.LayerAt(0)));
        Assert.Equal(seen, Look(document));

        foreach (var (format, tolerance) in new[] { (VectorExportFormat.Png, 0.0), (VectorExportFormat.Svg, 2.0) })
        {
            _dialogs.DialogAnswers[typeof(VectorExportViewModel)] = _ => new VectorExportRequest(format, new VectorExportOptions(TextAsPaths: format == VectorExportFormat.Svg), false);
            _dialogs.ExportPath = Path.Combine(_root, "final." + format.ToString().ToLowerInvariant());
            await viewModel.ExportCommand.ExecuteAsync(null);

            var exported = ImageImporter.Import(_dialogs.ExportPath, new SKSizeI(300, 200), Token);
            Assert.InRange(Difference(seen, OnWhite(exported.Layers[0].Pixels)), 0, tolerance);
        }

        _dialogs.DialogAnswers[typeof(VectorExportViewModel)] = _ => new VectorExportRequest(VectorExportFormat.Pdf, new VectorExportOptions(), false);
        _dialogs.ExportPath = Path.Combine(_root, "final.pdf");
        await viewModel.ExportCommand.ExecuteAsync(null);
        Assert.Equal("%PDF"u8.ToArray(), (await File.ReadAllBytesAsync(_dialogs.ExportPath, Token))[..4]);
        Assert.Empty(_dialogs.Messages);
    }

    /// <summary>An SVG has no page behind the drawing, as every program expects.</summary>
    private static byte[] OnWhite(PixelBuffer picture)
    {
        var page = RasterDocument.CreateBlank("Page", picture.Width, picture.Height, "Page", (255, 255, 255, 255));
        page.Layers.Add(new RasterLayer("Drawing", picture));
        return Flat(page);
    }

    private static string Describe(VectorNode node) =>
        $"{node.Name} {node.Transform} {node.Opacity} {node.IsVisible} {node.IsLocked}" + node switch
        {
            VectorGroup group => $" [{string.Join(", ", group.Children.Select(Describe))}]",
            VectorShape shape => $" {shape.Geometry.GetType().Name}",
            _ => string.Empty,
        };

    [Fact]
    public async Task A_video_project_comes_back_the_same_and_is_exported_as_seen_and_heard()
    {
        var clip = Path.Combine(_root, "clip.mp4");
        Ffmpeg($"-f lavfi -i testsrc=size=320x240:rate=25:duration=2 -f lavfi -i sine=frequency=440:duration=2 -c:v libx264 -crf 12 -pix_fmt yuv420p -g 10 -c:a aac -shortest \"{clip}\"");
        _dialogs.NewDocument = VideoDocument.CreateBlank("Trip", new VideoSettings(320, 240, FrameRate.Fps25), "Video 1", "Audio 1");
        await _main.NewVideoCommand.ExecuteAsync(null);
        var viewModel = Assert.IsType<VideoDocumentViewModel>(_main.ActiveDocument);
        await viewModel.ImportAsync([clip], addToTimeline: true);

        viewModel.SeekTo(FrameRate.Fps25.FrameToTime(15));
        viewModel.SplitAtPlayheadCommand.Execute(null);
        viewModel.SeekTo(FrameRate.Fps25.FrameToTime(30));
        viewModel.SplitAtPlayheadCommand.Execute(null);
        viewModel.SelectClip(viewModel.Project.Tracks[0].Clips[1].Id, additive: false);
        viewModel.RippleDeleteSelectedCommand.Execute(null);
        await viewModel.ImportAsync([_photo], addToTimeline: true);
        viewModel.SelectClip(viewModel.Project.Tracks[0].Clips[0].Id, additive: false);
        viewModel.ClipVolumePercent = 50;
        viewModel.ClipFadeInSeconds = 0.2m;
        viewModel.SeekTo(FrameRate.Fps25.FrameToTime(15));
        viewModel.AddTransitionCommand.Execute(TransitionKind.FadeWhite);
        Assert.Equal(3, viewModel.Project.Tracks[0].Clips.Length);

        var tracks = viewModel.Project.Tracks.Select(t => (t.Name, t.Kind, t.Volume, t.IsMuted)).ToArray();
        var clips = viewModel.Project.Tracks.Select(t => t.Clips).ToArray();
        var media = viewModel.Project.Media.Select(m => (m.Id, m.Path, m.Kind)).ToArray();

        viewModel = await SaveCloseAndReopen<VideoDocumentViewModel>("trip");
        var project = viewModel.Project;
        Assert.Equal(tracks, project.Tracks.Select(t => (t.Name, t.Kind, t.Volume, t.IsMuted)));
        Assert.All(project.Tracks.Zip(clips), p => Assert.Equal(p.Second, p.First.Clips));
        Assert.Equal(media, project.Media.Select(m => (m.Id, m.Path, m.Kind)));

        _dialogs.DialogAnswers[typeof(ExportVideoViewModel)] = _ =>
            new ExportSettings(Media.Export.ExportFormat.Mp4, 320, 240, FrameRate.Fps25, ExportQuality.Best, UseHardware: false);
        _dialogs.ExportPath = Path.Combine(_root, "trip.mp4");
        await viewModel.ExportCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.Messages);
        AssertLooksLikeTheViewer(project, _dialogs.ExportPath);
        AssertSoundsLikeTheMix(project, _dialogs.ExportPath);
    }

    private void AssertLooksLikeTheViewer(VideoDocument project, string file)
    {
        var timeline = PreviewTimeline.From(project);
        using var composer = new FrameComposer(_services.Media.Backend, _services.Media.Stills, 0, enlarge: true);
        using var decoder = _services.Media.Backend.OpenVideo(file, new VideoDecodeOptions());
        var count = 0;
        while (decoder.ReadNextFrame(Token) is { } exported)
        {
            // The still lasts several seconds: one picture of each second is enough there.
            var time = FrameRate.Fps25.FrameToTime(count);
            if (count < 60 || count % 25 == 0)
            {
                var shown = composer.FrameAt(timeline, timeline.ClipAt(time)!, time, 320, 240, Token).Pixels;
                Assert.InRange(Difference(shown, exported.Pixels), 0, 5);
            }

            count++;
        }

        Assert.InRange(count, FrameRate.Fps25.TimeToFrame(project.Duration) - 1, FrameRate.Fps25.TimeToFrame(project.Duration) + 1);
    }

    private void AssertSoundsLikeTheMix(VideoDocument project, string file)
    {
        const int Second = AudioFormat.SampleRate;
        var expected = new float[Second * 2];
        using (var mixer = new AudioMixer(AudioTimeline.From(project), _services.Media.Backend.OpenAudio))
        {
            mixer.MixInto(0, Second, expected, Token);
        }

        using var decoder = _services.Media.Backend.OpenAudio(file);
        var actual = new List<float>();
        while (actual.Count < expected.Length && decoder.ReadNext(Token) is { } block)
        {
            actual.AddRange(block.Samples);
        }

        double cross = 0, a = 0, b = 0;
        foreach (var (x, y) in expected.Zip(actual))
        {
            (cross, a, b) = (cross + (x * y), a + (x * x), b + (y * y));
        }

        Assert.True(a > 0);
        Assert.InRange(cross / Math.Sqrt(a * b), 0.99, 1.001);
        Assert.InRange(Math.Sqrt(b / a), 0.95, 1.05);
    }

    private static void Ffmpeg(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(FFmpegExecutable.Detect()!, "-hide_banner -loglevel error -y " + arguments) { UseShellExecute = false, RedirectStandardError = true })!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, errors);
    }
}
