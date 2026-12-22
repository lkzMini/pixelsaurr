using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.Tests;

public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pixelsaurr-app-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly AppServices _services;
    private readonly MainWindowViewModel _viewModel;

    public MainWindowViewModelTests()
    {
        Localizer.Instance.SetLanguage("en");
        _services = CreateServices();
        _viewModel = new MainWindowViewModel(_services, _dialogs);
    }

    public void Dispose()
    {
        _services.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private AppServices CreateServices()
    {
        var env = new Dictionary<string, string> { ["HOME"] = _root };
        return new AppServices(new AppPaths(k => env.GetValueOrDefault(k), isWindows: false), new SkiaRasterCodec(), new FakeAudio().Platform);
    }

    private string PathIn(string name) => Path.Combine(_root, name);

    private RasterDocumentViewModel NewRaster()
    {
        _dialogs.NewDocument = RasterDocument.CreateBlank("Image", 4, 4, "Background", null);
        _viewModel.NewImageCommand.Execute(null);
        return Assert.IsType<RasterDocumentViewModel>(_viewModel.ActiveDocument);
    }

    [Fact]
    public void Starts_with_only_the_start_page()
    {
        Assert.Same(_viewModel.StartPage, Assert.Single(_viewModel.Tabs));
        Assert.Null(_viewModel.ActiveDocument);
        Assert.False(_viewModel.SaveCommand.CanExecute(null));
        Assert.Equal("Pixelsaurr", _viewModel.WindowTitle);
    }

    [Fact]
    public void New_document_opens_in_a_tab_and_undo_works()
    {
        var document = NewRaster();

        document.AddLayerCommand.Execute(null);

        Assert.Equal(2, document.Layers.Count);
        Assert.True(document.Document.IsDirty);
        Assert.EndsWith("•", document.Header, StringComparison.Ordinal);
        Assert.Equal("Undo: Add layer", _viewModel.UndoHeader);
        Assert.True(_viewModel.UndoCommand.CanExecute(null));

        _viewModel.UndoCommand.Execute(null);

        Assert.Single(document.Layers);
        Assert.False(document.Document.IsDirty);
        Assert.True(_viewModel.RedoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Save_then_open_round_trip_and_recent_files()
    {
        var document = NewRaster();
        document.AddLayerCommand.Execute(null);
        _dialogs.SavePath = PathIn("my-image");

        Assert.True(await _viewModel.SaveDocumentAsync(document, saveAs: false));

        var saved = PathIn("my-image.pixelsaurr");
        Assert.True(File.Exists(saved));
        Assert.Equal("my-image", document.Document.Title);
        Assert.False(document.Document.IsDirty);
        Assert.Equal(saved, _viewModel.RecentFiles[0].Path);

        await _viewModel.CloseTabCommand.ExecuteAsync(document);
        await _viewModel.OpenPathAsync(saved);

        var reopened = Assert.IsType<RasterDocumentViewModel>(_viewModel.ActiveDocument);
        Assert.Equal(2, reopened.Layers.Count);
        Assert.Equal(saved, reopened.Document.FilePath);
    }

    [Fact]
    public async Task Opening_an_already_open_file_selects_its_tab()
    {
        var document = NewRaster();
        _dialogs.SavePath = PathIn("a.pixelsaurr");
        await _viewModel.SaveDocumentAsync(document, saveAs: false);
        _viewModel.ShowStartPageCommand.Execute(null);

        await _viewModel.OpenPathAsync(PathIn("a.pixelsaurr"));

        Assert.Same(document, _viewModel.ActiveDocument);
        Assert.Equal(2, _viewModel.Tabs.Count);
    }

    [Fact]
    public async Task Cancelled_save_dialog_saves_nothing()
    {
        var document = NewRaster();
        _dialogs.SavePath = null;

        Assert.False(await _viewModel.SaveDocumentAsync(document, saveAs: false));
        Assert.Null(document.Document.FilePath);
    }

    [Fact]
    public async Task Closing_dirty_tab_asks_and_cancel_keeps_it()
    {
        var document = NewRaster();
        document.AddLayerCommand.Execute(null);
        _dialogs.SaveChoices.Enqueue(SaveChangesChoice.Cancel);

        await _viewModel.CloseTabCommand.ExecuteAsync(document);

        Assert.Contains(document, _viewModel.Tabs);
        Assert.Equal(1, _dialogs.SaveChangesQuestions);
    }

    [Fact]
    public async Task Closing_dirty_tab_with_dont_save_closes_it()
    {
        var document = NewRaster();
        document.AddLayerCommand.Execute(null);
        _dialogs.SaveChoices.Enqueue(SaveChangesChoice.DontSave);

        await _viewModel.CloseTabCommand.ExecuteAsync(document);

        Assert.DoesNotContain(document, _viewModel.Tabs);
        Assert.Same(_viewModel.StartPage, _viewModel.SelectedTab);
    }

    [Fact]
    public async Task Clean_tab_closes_without_asking()
    {
        var document = NewRaster();

        await _viewModel.CloseTabCommand.ExecuteAsync(document);

        Assert.Equal(0, _dialogs.SaveChangesQuestions);
        Assert.Single(_viewModel.Tabs);
    }

    [Fact]
    public async Task Exit_is_cancelled_if_any_document_cancels()
    {
        NewRaster().AddLayerCommand.Execute(null);
        NewRaster().AddLayerCommand.Execute(null);
        _dialogs.SaveChoices.Enqueue(SaveChangesChoice.DontSave);
        _dialogs.SaveChoices.Enqueue(SaveChangesChoice.Cancel);

        Assert.False(await _viewModel.ConfirmCloseAllAsync());
        Assert.Equal(2, _dialogs.SaveChangesQuestions);
    }

    [Theory]
    [InlineData("notes.txt", "is not recognized")]
    public async Task Unknown_files_explain_why(string name, string expected)
    {
        await _viewModel.OpenPathAsync(PathIn(name));

        Assert.Contains(expected, Assert.Single(_dialogs.Messages).Message, StringComparison.Ordinal);
        Assert.Single(_viewModel.Tabs);
    }

    [Fact]
    public async Task Opening_an_image_creates_an_unmodified_raster_document()
    {
        var path = PathIn("photo.png");
        Imaging.ImageExporter.Export(new PixelBuffer(30, 10), null, path, new Imaging.ExportOptions(Imaging.ExportFormat.Png));

        await _viewModel.OpenPathAsync(path);

        var document = Assert.IsType<RasterDocumentViewModel>(_viewModel.ActiveDocument);
        Assert.Equal(("photo", 30, 10, false), (document.Raster.Title, document.Raster.Width, document.Raster.Height, document.Raster.IsDirty));
        Assert.Equal(path, _viewModel.RecentFiles[0].Path);
        Assert.False(_viewModel.IsBusy);

        await _viewModel.OpenPathAsync(path);
        Assert.Equal(2, _viewModel.Tabs.Count);
    }

    [Fact]
    public async Task Opening_an_svg_creates_an_editable_illustration()
    {
        var path = PathIn("drawing.svg");
        Directory.CreateDirectory(_root);
        await File.WriteAllTextAsync(path, """<svg xmlns="http://www.w3.org/2000/svg" width="200" height="100"><rect x="10" y="10" width="50" height="30" fill="#ff0000"/><filter id="f"/></svg>""");

        await _viewModel.OpenPathAsync(path);

        var document = Assert.IsType<VectorDocumentViewModel>(_viewModel.ActiveDocument);
        Assert.Equal((200.0, 100.0), (document.VectorDocument.Artboard.Width, document.VectorDocument.Artboard.Height));
        var shape = Assert.IsType<VectorShape>(Assert.Single(document.VectorDocument.LayerAt(0).Children));
        Assert.IsType<RectangleGeometry>(shape.Geometry);
        Assert.Equal("Rectangle 1", shape.Name);
        Assert.Empty(_dialogs.Messages);
        Assert.Equal(path, _viewModel.RecentFiles[0].Path);
    }

    [Fact]
    public async Task Broken_image_shows_clear_error()
    {
        var path = PathIn("rota.jpg");
        await File.WriteAllTextAsync(path, "not a jpeg", TestContext.Current.CancellationToken);

        await _viewModel.OpenPathAsync(path);

        Assert.Contains("rota.jpg", Assert.Single(_dialogs.Messages).Message, StringComparison.Ordinal);
        Assert.Single(_viewModel.Tabs);
    }

    [Fact]
    public async Task Corrupt_project_shows_clear_error_instead_of_crashing()
    {
        var path = PathIn("roto.pixelsaurr");
        await File.WriteAllTextAsync(path, "this is not a zip", TestContext.Current.CancellationToken);

        await _viewModel.OpenPathAsync(path);

        Assert.Contains("is not a valid Pixelsaurr project", Assert.Single(_dialogs.Messages).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_project_reports_file_not_found()
    {
        await _viewModel.OpenPathAsync(PathIn("no-existe.pixelsaurr"));

        Assert.Contains("does not exist", Assert.Single(_dialogs.Messages).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Autosave_then_recovery_in_a_new_session()
    {
        var document = NewRaster();
        document.AddLayerCommand.Execute(null);
        await _viewModel.Autosave.RunOnceAsync();
        SimulateCrash(_services.Autosave);

        using var nextServices = CreateServices();
        var nextDialogs = new FakeDialogs();
        var next = new MainWindowViewModel(nextServices, nextDialogs);
        await next.RecoverAsync();

        var recovered = Assert.IsType<RasterDocumentViewModel>(next.ActiveDocument);
        Assert.Equal(2, recovered.Layers.Count);
        Assert.True(recovered.Document.IsDirty);
        Assert.Empty(nextServices.Autosave.FindRecoverable());

        // A second crash right after recovering loses nothing either.
        Assert.True(File.Exists(AutosaveStore.ProjectFileFor(nextServices.Autosave.SessionDirectory, recovered.Document.Id)));
    }

    [Fact]
    public async Task Saving_twice_at_once_keeps_the_newest_state()
    {
        var document = NewRaster();
        _dialogs.SavePath = PathIn("twice.pixelsaurr");
        document.AddLayerCommand.Execute(null);

        var first = _viewModel.SaveDocumentAsync(document, saveAs: false);
        document.AddLayerCommand.Execute(null);
        var second = _viewModel.SaveDocumentAsync(document, saveAs: false);
        Assert.True(await first && await second);

        Assert.False(document.Document.IsDirty);
        var saved = Assert.IsType<RasterDocument>(_services.Serializer.Load(PathIn("twice.pixelsaurr"), PathIn("embedded")));
        Assert.Equal(3, saved.Layers.Count);
    }

    [Fact]
    public async Task Dismissed_recovery_keeps_autosaves_for_later()
    {
        NewRaster().AddLayerCommand.Execute(null);
        await _viewModel.Autosave.RunOnceAsync();
        SimulateCrash(_services.Autosave);

        using var nextServices = CreateServices();
        var next = new MainWindowViewModel(nextServices, new FakeDialogs { Recovery = _ => null });
        await next.RecoverAsync();

        Assert.Single(next.Tabs);
        Assert.Single(nextServices.Autosave.FindRecoverable());
    }

    [Fact]
    public async Task Autosave_skips_unchanged_documents_and_saved_ones_are_forgotten()
    {
        var document = NewRaster();
        document.AddLayerCommand.Execute(null);
        await _viewModel.Autosave.RunOnceAsync();
        var autosaved = AutosaveStore.ProjectFileFor(_services.Autosave.SessionDirectory, document.Document.Id);
        var firstWrite = File.GetLastWriteTimeUtc(autosaved);

        await Task.Delay(20, TestContext.Current.CancellationToken);
        await _viewModel.Autosave.RunOnceAsync();
        Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(autosaved));

        _dialogs.SavePath = PathIn("guardado.pixelsaurr");
        await _viewModel.SaveDocumentAsync(document, saveAs: false);
        Assert.False(File.Exists(autosaved));
    }

    [Fact]
    public void Settings_change_applies_undo_limits_to_open_documents()
    {
        var document = NewRaster();
        var settings = _services.Settings.Clone();
        settings.UndoMaxSteps = 3;

        _services.UpdateSettings(settings);

        Assert.Equal(3, document.Document.History.MaxSteps);
    }

    [Fact]
    public void Language_switch_updates_tab_header_and_menu_texts()
    {
        try
        {
            var settings = _services.Settings.Clone();
            settings.Language = "es";
            _services.UpdateSettings(settings);

            Assert.Equal("Inicio", _viewModel.StartPage.Header);
            Assert.Equal("Deshacer", _viewModel.UndoHeader);
        }
        finally
        {
            Localizer.Instance.SetLanguage("en");
        }
    }

    [Fact]
    public void Video_tracks_are_inserted_after_the_last_video_track()
    {
        _dialogs.NewDocument = VideoDocument.CreateBlank("V", VideoSettings.Default, "Video 1", "Audio 1");
        _viewModel.NewVideoCommand.Execute(null);
        var video = Assert.IsType<VideoDocumentViewModel>(_viewModel.ActiveDocument);

        video.AddVideoTrackCommand.Execute(null);
        video.AddAudioTrackCommand.Execute(null);

        Assert.Equal(
            [TrackKind.Video, TrackKind.Video, TrackKind.Audio, TrackKind.Audio],
            video.Tracks.Select(t => t.Kind));
        Assert.Equal("Video 2", video.Tracks[1].Name);
    }

    internal static void SimulateCrash(AutosaveStore store)
    {
        var lockField = typeof(AutosaveStore).GetField("_lock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        ((FileStream)lockField.GetValue(store)!).Dispose();
    }
}
