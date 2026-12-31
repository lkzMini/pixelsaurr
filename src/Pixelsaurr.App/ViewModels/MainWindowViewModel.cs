using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Files;
using Pixelsaurr.Core.Migration;
using Pixelsaurr.Core.Projects;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IDialogService _dialogs;

    public MainWindowViewModel(AppServices services, IDialogService dialogs)
    {
        _services = services;
        _dialogs = dialogs;
        Guide = new GuideViewModel(services);
        StartPage = new StartPageViewModel(this);
        Tabs.Add(StartPage);
        SelectedTab = StartPage;
        Autosave = new AutosaveService(services, () => Documents.Select(d => d.Document));
        RefreshRecentFiles();
        services.SettingsChanged += (_, _) => ApplySettings();
        Localizer.Instance.LanguageChanged += (_, _) => RefreshTexts();
    }

    /// <summary>Raised when the user asks to quit (menu or Ctrl+Q); the window runs the unsaved-changes check.</summary>
    public event EventHandler? ExitRequested;

    public ObservableCollection<TabViewModel> Tabs { get; } = [];

    public StartPageViewModel StartPage { get; }

    public GuideViewModel Guide { get; }

    public AutosaveService Autosave { get; }

    public IEnumerable<DocumentViewModel> Documents => Tabs.OfType<DocumentViewModel>();

    public ObservableCollection<RecentFileViewModel> RecentFiles { get; } = [];

    public bool HasRecentFiles => RecentFiles.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveDocument), nameof(ActiveRaster), nameof(ActiveCanvas), nameof(ActiveVector), nameof(ActiveVideo), nameof(ActiveExport), nameof(WindowTitle), nameof(UndoHeader), nameof(RedoHeader))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(SaveAsCommand), nameof(CloseTabCommand), nameof(UndoCommand), nameof(RedoCommand))]
    public partial TabViewModel? SelectedTab { get; set; }

    public DocumentViewModel? ActiveDocument => SelectedTab as DocumentViewModel;

    public RasterDocumentViewModel? ActiveRaster => SelectedTab as RasterDocumentViewModel;

    public VectorDocumentViewModel? ActiveVector => SelectedTab as VectorDocumentViewModel;

    public VideoDocumentViewModel? ActiveVideo => SelectedTab as VideoDocumentViewModel;

    public ICanvasDocument? ActiveCanvas => SelectedTab as ICanvasDocument;

    /// <summary>File → Export of whatever is open; null when there is nothing to export.</summary>
    public System.Windows.Input.ICommand? ActiveExport => ActiveCanvas?.ExportCommand ?? ActiveVideo?.ExportCommand;

    public string WindowTitle => ActiveDocument is { } document ? $"{document.Header} — Pixelsaurr" : "Pixelsaurr";

    public string UndoHeader => ActiveDocument?.Document.History.UndoDescription is { } key
        ? Localizer.Instance.Format("Cmd_UndoWith", Localizer.Instance[key])
        : Localizer.Instance["Cmd_Undo"];

    public string RedoHeader => ActiveDocument?.Document.History.RedoDescription is { } key
        ? Localizer.Instance.Format("Cmd_RedoWith", Localizer.Instance[key])
        : Localizer.Instance["Cmd_Redo"];

    public bool IsDarkTheme => _services.Settings.Theme == AppTheme.Dark;

    public bool IsLightTheme => _services.Settings.Theme == AppTheme.Light;

    public Dictionary<string, double> PanelSizes => _services.Settings.PanelSizes;

    public DocumentViewModel AddDocument(Document document, string? embeddedMediaDirectory = null)
    {
        document.History.SetLimits(_services.Settings.UndoMaxSteps, _services.Settings.UndoMaxBytes);
        var viewModel = DocumentViewModel.Create(document, embeddedMediaDirectory ?? _services.EmbeddedMediaDirectory(document.Id), _dialogs, _services);
        document.PropertyChanged += (_, _) => OnDocumentChanged(viewModel);
        document.History.Changed += (_, _) => OnDocumentChanged(viewModel);
        if (viewModel is VideoDocumentViewModel video)
        {
            video.SummaryRequested = () => CreateSummaryAsync(video);
        }

        Tabs.Add(viewModel);
        SelectedTab = viewModel;
        Notice = Localizer.Instance.Format("Tab_Opened", viewModel.Header);
        return viewModel;
    }

    public async Task OpenPathsAsync(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            await OpenPathAsync(path);
        }
    }

    /// <summary>Pictures dropped on an open image or illustration are added to it; anything else is opened.</summary>
    public async Task DropPathsAsync(IReadOnlyList<string> paths, bool overCanvas)
    {
        if (!overCanvas || ActiveDocument is not ICanvasDocument canvas)
        {
            await OpenPathsAsync(paths);
            return;
        }

        var pictures = paths.Where(p => FileTypes.Classify(p) is FileCategory.RasterImage or FileCategory.VectorImage).ToList();
        foreach (var path in pictures)
        {
            await canvas.AddFileAsync(path);
        }

        await OpenPathsAsync([.. paths.Except(pictures)]);
    }

    public async Task OpenPathAsync(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (Documents.FirstOrDefault(d => FilePaths.AreSame(d.Document.FilePath, fullPath)
            || (d.Document is RasterDocument r && !r.IsDirty && FilePaths.AreSame(r.SourceFile, fullPath))) is { } open)
        {
            SelectedTab = open;
            return;
        }

        var loc = Localizer.Instance;
        var name = Path.GetFileName(fullPath);
        switch (FileTypes.Classify(fullPath))
        {
            case FileCategory.Project:
                await OpenProjectAsync(fullPath);
                break;
            case FileCategory.RasterImage:
                await OpenImageAsync(fullPath);
                break;
            case FileCategory.VectorImage:
                await OpenSvgAsync(fullPath);
                break;
            case FileCategory.Video or FileCategory.Audio:
                await OpenMediaAsync(fullPath);
                break;
            default:
                await _dialogs.ShowMessageAsync(loc["Error_OpenTitle"], loc.Format("Error_UnknownFormat", name));
                break;
        }
    }

    /// <summary>Saves <paramref name="document"/>; returns false if the user cancelled or saving failed.</summary>
    public async Task<bool> SaveDocumentAsync(DocumentViewModel document, bool saveAs)
    {
        document.FinishGesture();
        var model = document.Document;
        var path = model.FilePath;
        if (saveAs || path is null)
        {
            path = await PickSavePathAsync(model.Title + ProjectFormat.Extension);
            if (path is null)
            {
                return false;
            }

            model.Title = Path.GetFileNameWithoutExtension(path);
        }

        // One save at a time, or the older state could be the last one to reach the disk.
        await document.SaveTurn.WaitAsync();
        try
        {
            return await SaveToAsync(document, path);
        }
        finally
        {
            document.SaveTurn.Release();
        }
    }

    /// <summary>A short notice about something that just happened, such as a tab that was opened; empty when there is none.</summary>
    [ObservableProperty]
    public partial string Notice { get; set; } = string.Empty;

    [RelayCommand]
    private void DismissNotice() => Notice = string.Empty;

    /// <summary>
    /// A copy of a video project without the pauses of its voice, saved without asking next to it (next to its video
    /// when the project was never saved) under a free name, and opened in another tab. The project it is made from
    /// stays as it is.
    /// </summary>
    public async Task CreateSummaryAsync(VideoDocumentViewModel video)
    {
        ArgumentNullException.ThrowIfNull(video);
        var loc = Localizer.Instance;
        video.FinishGesture();
        var source = video.Document.FilePath ?? MainMediaOf(video.Project);
        try
        {
            var pauses = await video.PausesAsync();
            if (pauses.Count == 0 || video.SilenceTrack is not { } voice)
            {
                await _dialogs.ShowMessageAsync(loc["Summary_Title"], loc["Summary_NoPauses"]);
                return;
            }

            var name = $"{(source is null ? video.Document.Title : Path.GetFileNameWithoutExtension(source))} - {loc["Summary_Suffix"]}";
            var summary = VideoSummary.Create(video.Project, pauses, [voice.Id], name);
            if (await SaveSummaryAsync(summary, source is null ? null : Path.GetDirectoryName(source), name) is not { } path)
            {
                return;
            }

            await OpenPathAsync(path);
            var done = loc.Format("Summary_Done", Path.GetFileName(path), Path.GetDirectoryName(path)!);
            if (ActiveDocument is VideoDocumentViewModel opened)
            {
                opened.StatusMessage = done;
            }

            Notice = done;
        }
        catch (OperationCanceledException)
        {
            // The project was closed while its voice was being listened to.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Error($"Summary of {video.Document.FilePath}", ex);
            await _dialogs.ShowMessageAsync(loc["Error_SaveTitle"], ErrorMessages.ForFile(ex, source ?? video.Document.Title));
        }
    }

    /// <summary>The video the project is about: the first one on the timeline; with sound alone, its first file.</summary>
    private static string? MainMediaOf(VideoDocument project)
    {
        var first = project.Tracks.OrderBy(t => t.Kind == TrackKind.Video ? 0 : 1)
            .SelectMany(t => t.Clips.Where(c => c.Title is null))
            .Select(c => project.Media.FirstOrDefault(m => m.Id == c.MediaId))
            .FirstOrDefault(m => m is not null);
        return first?.Path;
    }

    /// <summary>
    /// Writes the summary in <paramref name="folder"/>; only when that cannot be done does it ask where. Returns the
    /// file written, or null when the question was cancelled.
    /// </summary>
    private async Task<string?> SaveSummaryAsync(VideoDocument summary, string? folder, string name)
    {
        while (true)
        {
            if (folder is null)
            {
                if (await PickSavePathAsync(name + ProjectFormat.Extension) is not { } picked)
                {
                    return null;
                }

                (folder, name) = (Path.GetDirectoryName(Path.GetFullPath(picked))!, Path.GetFileNameWithoutExtension(picked));
            }

            var path = FreeSummaryPath(folder, name);
            summary.Title = Path.GetFileNameWithoutExtension(path);
            var copied = new List<(MediaReference Media, string From)>();
            try
            {
                CopyUnsavedTakes(summary, path, copied);
                await _services.Serializer.SaveAsync(ProjectSerializer.CreateSnapshot(summary), path);
                return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Writing the summary {path}", ex);
                foreach (var (media, from) in copied)
                {
                    File.Delete(media.Path);
                    media.Path = from;
                }

                await _dialogs.ShowMessageAsync(Localizer.Instance["Summary_Title"], Localizer.Instance.Format("Summary_Folder", folder));
                folder = null;
            }
        }
    }

    /// <summary>
    /// Recordings of a project that was never saved move next to it when it is saved, so the summary takes copies of
    /// its own.
    /// </summary>
    private void CopyUnsavedTakes(VideoDocument summary, string path, List<(MediaReference Media, string From)> copied)
    {
        var unsaved = Path.GetFullPath(_services.Paths.RecordingsDirectory) + Path.DirectorySeparatorChar;
        foreach (var media in summary.Media.Where(m => m.Kind != MediaKind.Title && m.Exists
            && Path.GetFullPath(m.Path).StartsWith(unsaved, StringComparison.OrdinalIgnoreCase)))
        {
            var stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
            var number = 1;
            var target = $"{stem} {number:000}.wav";
            while (File.Exists(target))
            {
                target = $"{stem} {++number:000}.wav";
            }

            File.Copy(media.Path, target, overwrite: false);
            copied.Add((media, media.Path));
            media.Path = target;
        }
    }

    /// <summary>The name in that folder, numbered when it is taken: nothing is overwritten.</summary>
    private string FreeSummaryPath(string folder, string name)
    {
        var stem = Path.Combine(folder, name);
        var path = stem + ProjectFormat.Extension;
        for (var number = 2; File.Exists(path) || Documents.Any(d => FilePaths.AreSame(d.Document.FilePath, path)); number++)
        {
            path = $"{stem} {number}{ProjectFormat.Extension}";
        }

        return path;
    }

    /// <summary>
    /// Always a file with the extension of the app. When it has to be corrected and there already is a file with that
    /// name, the dialog opens again with it, so that the system asks before replacing it.
    /// </summary>
    private async Task<string?> PickSavePathAsync(string suggestedName)
    {
        while (await _dialogs.PickSavePathAsync(suggestedName) is { } path)
        {
            if (path.EndsWith(ProjectFormat.Extension, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            path = ProjectFormat.IsLienzoFile(path) ? Path.ChangeExtension(path, ProjectFormat.Extension) : path + ProjectFormat.Extension;
            if (!File.Exists(path))
            {
                return path;
            }

            suggestedName = Path.GetFileName(path);
        }

        return null;
    }

    private async Task<bool> SaveToAsync(DocumentViewModel document, string path)
    {
        var model = document.Document;
        var savePoint = model.History.CaptureSavePoint();
        var pending = PendingSave.Nothing;
        document.IsSaving = true;
        try
        {
            pending = await document.PrepareSaveAsync(path);
            await _services.Serializer.SaveAsync(ProjectSerializer.CreateSnapshot(model), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            pending.Rollback();
            Log.Error($"Saving {path}", ex);
            await _dialogs.ShowMessageAsync(Localizer.Instance["Error_SaveTitle"], ErrorMessages.ForFile(ex, path));
            return false;
        }
        finally
        {
            document.IsSaving = false;
        }

        pending.Commit();
        model.MarkSaved(Path.GetFullPath(path), savePoint);
        Autosave.Forget(model.Id);
        RememberRecent(path);
        if (document is ICanvasDocument canvas)
        {
            canvas.StatusMessage = Localizer.Instance.Format("Status_ProjectSaved", Path.GetFileName(path));
        }

        return true;
    }

    /// <summary>Asks about every unsaved document. Returns false if the user cancelled.</summary>
    public async Task<bool> ConfirmCloseAllAsync()
    {
        foreach (var document in Documents)
        {
            document.FinishPendingWork();
        }

        foreach (var document in Documents.ToList())
        {
            if (!await ConfirmStopAsync(document))
            {
                return false;
            }
        }

        foreach (var document in Documents.Where(d => d.Document.IsDirty).ToList())
        {
            if (!await ConfirmCloseAsync(document))
            {
                return false;
            }
        }

        await Task.WhenAll(Documents.Select(d => d.StopBackgroundWorkAsync()));
        return true;
    }

    private async Task<bool> ConfirmStopAsync(DocumentViewModel document)
    {
        if (!document.HasBackgroundWork)
        {
            return true;
        }

        SelectedTab = document;
        return await _dialogs.AskStopExportAsync(document.Document.Title);
    }

    /// <summary>
    /// First start with the new name: brings the documents Lienzo kept, before looking for something to recover.
    /// Cancelling or failing leaves the rest for the next start.
    /// </summary>
    public async Task CopyLienzoDataAsync(LienzoData lienzo)
    {
        using (lienzo)
        {
            if (!lienzo.IsPending)
            {
                return;
            }

            using var cancellation = new CancellationTokenSource();
            _busy = cancellation;
            BusyText = Localizer.Instance["Busy_CopyingLienzo"];
            IsBusy = true;
            try
            {
                await Task.Run(() => lienzo.CopyDocuments(cancellation.Token));
            }
            catch (OperationCanceledException)
            {
                Log.Info("Copying the data of Lienzo was cancelled; the next start goes on");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("Copying the data of Lienzo", ex);
            }
            finally
            {
                IsBusy = false;
                _busy = null;
            }

            _services.Settings.RecentFiles = [.. _services.Settings.RecentFiles.Select(p => LienzoData.Resolve(_services.Paths, p))];
            _services.SaveSettings();
            RefreshRecentFiles();
            foreach (var failure in lienzo.Failures)
            {
                Log.Error($"Copying {failure.Path}", failure.Error);
            }

            if (lienzo.Failures.Count > 0)
            {
                await _dialogs.ShowMessageAsync(
                    Localizer.Instance["Warning_Title"],
                    Localizer.Instance.Format("Warning_LienzoNotCopied", string.Join(Environment.NewLine, lienzo.Failures.Take(5).Select(f => f.Path))));
            }
        }
    }

    /// <summary>Loads a project and points it to the copies of the recordings that Lienzo kept.</summary>
    private async Task<Document> LoadProjectAsync(Func<Document> load)
    {
        var document = await Task.Run(load);
        foreach (var media in (document as VideoDocument)?.Media ?? [])
        {
            if (media.Kind != MediaKind.Title)
            {
                media.Path = LienzoData.Resolve(_services.Paths, media.Path);
            }
        }

        return document;
    }

    /// <summary>Offers to recover documents left by a session that did not exit cleanly.</summary>
    public async Task RecoverAsync()
    {
        IReadOnlyList<RecoverableDocument> found;
        try
        {
            found = _services.Autosave.FindRecoverable();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Looking for autosaves", ex);
            return;
        }

        if (found.Count == 0)
        {
            return;
        }

        var chosen = await _dialogs.AskRecoveryAsync(found);
        if (chosen is null)
        {
            return;
        }

        var failed = new List<RecoverableDocument>();
        foreach (var item in chosen)
        {
            try
            {
                var embedded = _services.EmbeddedMediaDirectory(item.Info.DocumentId);
                await using var stream = File.OpenRead(item.ProjectFile);
                var document = await LoadProjectAsync(() => _services.Serializer.Load(stream, Path.GetDirectoryName(item.Info.OriginalPath), embedded));
                document.FilePath = item.Info.OriginalPath is { } original ? LienzoData.Resolve(_services.Paths, original) : null;
                document.MarkDirty();
                AddDocument(document, embedded);
            }
            catch (Exception ex) when (ex is IOException or ProjectFormatException or UnauthorizedAccessException)
            {
                Log.Error($"Recovering {item.ProjectFile}", ex);
                failed.Add(item);
                await _dialogs.ShowMessageAsync(Localizer.Instance["Error_OpenTitle"], ErrorMessages.ForFile(ex, item.ProjectFile));
            }
        }

        // The recovered documents exist only in memory until this session has its own copy of them.
        await Autosave.RunOnceAsync();
        foreach (var item in found.Except(failed).Where(i => !chosen.Contains(i) || Autosave.Holds(i.Info.DocumentId)))
        {
            try
            {
                AutosaveStore.Discard(item);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Discarding {item.ProjectFile}", ex);
            }
        }
    }

    public async Task ShowStartupWarningsAsync()
    {
        if (_services.CorruptSettingsBackup is { } backup)
        {
            await _dialogs.ShowMessageAsync(Localizer.Instance["Warning_Title"], Localizer.Instance.Format("Warning_SettingsCorrupt", backup));
        }
    }

    [RelayCommand]
    private Task NewImage() => NewDocumentAsync(DocumentKind.Raster);

    [RelayCommand]
    private Task NewIllustration() => NewDocumentAsync(DocumentKind.Vector);

    [RelayCommand]
    private Task NewVideo() => NewDocumentAsync(DocumentKind.Video);

    [RelayCommand]
    private async Task Open() => await OpenPathsAsync(await _dialogs.PickFilesToOpenAsync());

    [RelayCommand]
    private Task OpenRecent(string path) => OpenPathAsync(path);

    [RelayCommand(CanExecute = nameof(HasActiveDocument))]
    private async Task Save()
    {
        if (ActiveDocument is { } document)
        {
            await SaveDocumentAsync(document, saveAs: false);
        }
    }

    [RelayCommand(CanExecute = nameof(HasActiveDocument))]
    private async Task SaveAs()
    {
        if (ActiveDocument is { } document)
        {
            await SaveDocumentAsync(document, saveAs: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCloseTab))]
    private async Task CloseTab(TabViewModel? tab)
    {
        tab ??= SelectedTab;
        if (tab is not DocumentViewModel document)
        {
            return;
        }

        document.FinishPendingWork();
        if (!await ConfirmStopAsync(document) || (document.Document.IsDirty && !await ConfirmCloseAsync(document)))
        {
            return;
        }

        await document.StopBackgroundWorkAsync();
        var index = Tabs.IndexOf(document);
        Tabs.Remove(document);
        document.Close();
        Autosave.Forget(document.Document.Id);
        document.Document.History.Clear();
        DeleteEmbeddedMedia(document);
        if (ReferenceEquals(SelectedTab, document) || SelectedTab is null)
        {
            SelectedTab = Tabs[Math.Min(index, Tabs.Count - 1)];
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => ActiveDocument?.Undo();

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => ActiveDocument?.Redo();

    [RelayCommand]
    private void NextTab() => SelectedTab = Tabs[(Tabs.IndexOf(SelectedTab!) + 1) % Tabs.Count];

    [RelayCommand]
    private void PreviousTab() => SelectedTab = Tabs[(Tabs.IndexOf(SelectedTab!) - 1 + Tabs.Count) % Tabs.Count];

    [RelayCommand]
    private void ShowStartPage() => SelectedTab = StartPage;

    [RelayCommand]
    private Task ShowSettings() => _dialogs.ShowSettingsAsync(new SettingsViewModel(_services));

    [RelayCommand]
    private Task ShowShortcuts() => _dialogs.ShowShortcutsAsync();

    [RelayCommand]
    private void ShowGuide() => Guide.Show();

    [RelayCommand]
    private void SetTheme(string theme)
    {
        var settings = _services.Settings.Clone();
        settings.Theme = Enum.Parse<AppTheme>(theme);
        _services.UpdateSettings(settings);
    }

    [RelayCommand]
    private void Exit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    private bool HasActiveDocument() => ActiveDocument is not null;

    private bool CanCloseTab(TabViewModel? tab) => (tab ?? SelectedTab) is DocumentViewModel;

    private bool CanUndo() => ActiveDocument?.Document.History.CanUndo == true;

    private bool CanRedo() => ActiveDocument?.Document.History.CanRedo == true;

    private async Task NewDocumentAsync(DocumentKind kind)
    {
        if (await _dialogs.AskNewDocumentAsync(kind) is { } document)
        {
            AddDocument(document);
        }
    }

    /// <summary>Opening an image runs in the background with a cancellable overlay (24 MP JPEG ≈ 0.3–0.8 s).</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string BusyText { get; set; } = string.Empty;

    private CancellationTokenSource? _busy;

    [RelayCommand]
    private void CancelBusy() => _busy?.Cancel();

    /// <summary>SVG opens as an editable illustration whose artboard is the SVG page.</summary>
    private async Task OpenSvgAsync(string path)
    {
        var loc = Localizer.Instance;
        Vector.SvgImport import;
        try
        {
            import = await Task.Run(() => Vector.SvgImporter.Load(path, VectorDocumentViewModel.ImportedNames()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error($"Opening {path}", ex);
            await _dialogs.ShowMessageAsync(loc["Error_OpenTitle"], ErrorMessages.ForFile(ex, path));
            return;
        }

        var document = VectorDocument.CreateBlank(Path.GetFileNameWithoutExtension(path), new Artboard("Custom", import.Width, import.Height), loc.Format("Doc_LayerN", 1));
        foreach (var node in import.Nodes)
        {
            document.LayerAt(0).Children.Add(node);
        }

        foreach (var (id, bytes) in import.Images)
        {
            document.Images[id] = bytes;
        }

        AddDocument(document);
        RememberRecent(path);
        if (import.Warnings.Count > 0)
        {
            await _dialogs.ShowMessageAsync(loc["Warning_Title"], loc.Format("Warning_SvgSkipped", Path.GetFileName(path), string.Join(", ", import.Warnings)));
        }
    }

    /// <summary>File → Open SVG as image: rasterizes an SVG at a chosen size into the image editor.</summary>
    [RelayCommand]
    private async Task OpenSvgAsImage()
    {
        foreach (var path in (await _dialogs.PickFilesToOpenAsync()).Where(Imaging.ImageFormats.IsSvg))
        {
            await OpenImageAsync(Path.GetFullPath(path));
        }
    }

    private async Task OpenImageAsync(string path)
    {
        var loc = Localizer.Instance;
        SkiaSharp.SKSizeI? svgSize = null;
        if (Imaging.ImageFormats.IsSvg(path))
        {
            try
            {
                var intrinsic = Imaging.ImageImporter.ProbeSvgSize(path);
                var answer = await _dialogs.ShowDialogAsync(new ResizeViewModel(loc["Svg_Title"], intrinsic.Width, intrinsic.Height, showMethod: false));
                if (answer is null)
                {
                    return;
                }

                svgSize = new SkiaSharp.SKSizeI(answer.Width, answer.Height);
            }
            catch (Imaging.ImageException ex)
            {
                await _dialogs.ShowMessageAsync(loc["Error_OpenTitle"], ErrorMessages.ForFile(ex, path));
                return;
            }
        }

        using var cancellation = new CancellationTokenSource();
        _busy = cancellation;
        BusyText = loc.Format("Busy_Opening", Path.GetFileName(path));
        IsBusy = true;
        Imaging.ImportResult result;
        try
        {
            result = await Imaging.ImageImporter.ImportAsync(path, svgSize, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is Imaging.ImageException or IOException or UnauthorizedAccessException)
        {
            Log.Error($"Opening {path}", ex);
            await _dialogs.ShowMessageAsync(loc["Error_OpenTitle"], ErrorMessages.ForFile(ex, path));
            return;
        }
        finally
        {
            IsBusy = false;
            _busy = null;
        }

        var document = result.ToDocument(Path.GetFileNameWithoutExtension(path), loc["Doc_BackgroundLayer"]);
        document.SourceFile = path;
        AddDocument(document);
        RememberRecent(path);
        foreach (var warning in result.Warnings)
        {
            await _dialogs.ShowMessageAsync(loc["Warning_Title"], loc.Format("Warning_" + warning, Path.GetFileName(path)));
        }
    }

    /// <summary>A video or audio file opens as a new project with the file in the library and on the timeline.</summary>
    private async Task OpenMediaAsync(string path)
    {
        var loc = Localizer.Instance;
        var settings = VideoSettings.Default;
        try
        {
            var analysis = await _services.Media.CreateAnalyzer().AnalyzeAsync(path);
            if (analysis.Properties.Video is { Width: > 0, Height: > 0 } video && analysis.Kind == MediaKind.Video)
            {
                settings = new VideoSettings(video.Width / 2 * 2, video.Height / 2 * 2, ProjectFrameRate(video.FrameRate));
            }
        }
        catch (Exception ex) when (ex is Media.MediaException or Imaging.ImageException or IOException)
        {
            Log.Error($"Opening {path}", ex);
            await _dialogs.ShowMessageAsync(loc["Error_OpenTitle"], ex is Media.MediaException { Error: Media.MediaError.UnsupportedFormat }
                ? loc.Format("Error_MediaUnsupported", Path.GetFileName(path))
                : ErrorMessages.ForFile(ex, path));
            return;
        }

        var document = VideoDocument.CreateBlank(Path.GetFileNameWithoutExtension(path), settings, loc.Format("Doc_VideoTrackN", 1), loc.Format("Doc_AudioTrackN", 1));
        var viewModel = (VideoDocumentViewModel)AddDocument(document);
        await viewModel.ImportAsync([path], addToTimeline: true);
        RememberRecent(path);
    }

    /// <summary>The project follows the first clip's rate when it is a standard one; a variable or odd rate gives 30 fps.</summary>
    private static Core.Timeline.FrameRate ProjectFrameRate(Core.Timeline.FrameRate source) =>
        Core.Timeline.FrameRate.FromDouble(source.Value) is var rate && Math.Abs(rate.Value - source.Value) < 0.01 && rate.Value is >= 12 and <= 60
            ? rate
            : Core.Timeline.FrameRate.Fps30;

    private async Task OpenProjectAsync(string path)
    {
        var embedded = _services.EmbeddedMediaDirectory(Guid.NewGuid());
        try
        {
            var document = await LoadProjectAsync(() => _services.Serializer.Load(path, embedded));
            var opened = AddDocument(document, embedded);
            RememberRecent(path);
            if (opened is VideoDocumentViewModel video)
            {
                await video.OfferRelinkAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectFormatException)
        {
            Log.Error($"Opening {path}", ex);
            await _dialogs.ShowMessageAsync(Localizer.Instance["Error_OpenTitle"], ErrorMessages.ForFile(ex, path));
        }
    }

    private async Task<bool> ConfirmCloseAsync(DocumentViewModel document)
    {
        SelectedTab = document;
        return await _dialogs.AskSaveChangesAsync(document.Document.Title) switch
        {
            SaveChangesChoice.Save => await SaveDocumentAsync(document, saveAs: false),
            SaveChangesChoice.DontSave => true,
            _ => false,
        };
    }

    private void OnDocumentChanged(DocumentViewModel document)
    {
        if (!ReferenceEquals(document, SelectedTab))
        {
            return;
        }

        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(UndoHeader));
        OnPropertyChanged(nameof(RedoHeader));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        SaveAsCommand.NotifyCanExecuteChanged();
    }

    private void RememberRecent(string path)
    {
        _services.Settings.AddRecentFile(path);
        _services.SaveSettings();
        RefreshRecentFiles();
    }

    private void RefreshRecentFiles()
    {
        RecentFiles.Clear();
        foreach (var path in _services.Settings.RecentFiles)
        {
            RecentFiles.Add(new RecentFileViewModel(path));
        }

        OnPropertyChanged(nameof(HasRecentFiles));
    }

    private void ApplySettings()
    {
        var settings = _services.Settings;
        Localizer.Instance.SetLanguage(settings.Language);
        ThemeService.Apply(settings.Theme);
        foreach (var document in Documents)
        {
            document.Document.History.SetLimits(settings.UndoMaxSteps, settings.UndoMaxBytes);
        }

        Autosave.Start(settings.AutosaveIntervalSeconds);
        RefreshRecentFiles();
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
    }

    private void RefreshTexts()
    {
        foreach (var tab in Tabs)
        {
            tab.RefreshTexts();
        }

        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(UndoHeader));
        OnPropertyChanged(nameof(RedoHeader));
    }

    private static void DeleteEmbeddedMedia(DocumentViewModel document)
    {
        try
        {
            if (Directory.Exists(document.EmbeddedMediaDirectory))
            {
                Directory.Delete(document.EmbeddedMediaDirectory, recursive: true);
            }
        }
        catch (IOException ex)
        {
            Log.Error("Deleting extracted media", ex);
        }
    }
}
