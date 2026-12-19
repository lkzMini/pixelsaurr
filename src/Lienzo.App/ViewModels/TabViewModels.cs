using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lienzo.App.Services;
using Lienzo.Core.Commands;
using Lienzo.Core.Documents;

namespace Lienzo.App.ViewModels;

public abstract class TabViewModel : ObservableObject
{
    public abstract string Header { get; }

    public virtual bool IsClosable => true;

    /// <summary>Re-reads every localized text (after a language change).</summary>
    public void RefreshTexts() => OnPropertyChanged(string.Empty);

    protected static Localizer Loc => Localizer.Instance;
}

public sealed class StartPageViewModel(MainWindowViewModel main) : TabViewModel
{
    public MainWindowViewModel Main => main;

    public override string Header => Loc["Tab_Start"];

    public override bool IsClosable => false;
}

public sealed record RecentFileViewModel(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    public bool Exists => File.Exists(Path);
}

public abstract partial class DocumentViewModel : TabViewModel
{
    private CancellationTokenSource? _busy;

    protected DocumentViewModel(Document document, string embeddedMediaDirectory, IDialogService dialogs)
    {
        Document = document;
        Dialogs = dialogs;
        EmbeddedMediaDirectory = embeddedMediaDirectory;
        document.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
        document.History.Changed += (_, _) => OnPropertyChanged(nameof(HistoryText));
    }

    public Document Document { get; }

    protected IDialogService Dialogs { get; }

    /// <summary>A long operation (open, filter, resize, export) runs in the background; the view shows a cancellable overlay.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string BusyText { get; set; } = string.Empty;

    /// <summary>Last finished action shown in the status bar (e.g. "Exported to …").</summary>
    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [RelayCommand]
    private void CancelBusy() => _busy?.Cancel();

    /// <summary>
    /// Runs <paramref name="work"/> off the UI thread with the busy overlay. Returns null if it was cancelled
    /// or failed (the error is shown to the user). Only one operation runs at a time.
    /// </summary>
    protected async Task<T?> RunBusyAsync<T>(string text, Func<CancellationToken, T> work)
        where T : class
    {
        if (IsBusy)
        {
            return null;
        }

        using var cancellation = new CancellationTokenSource();
        _busy = cancellation;
        BusyText = text;
        IsBusy = true;
        try
        {
            return await Task.Run(() => work(cancellation.Token), cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception e) when (e is Imaging.ImageException or IOException or UnauthorizedAccessException or ImageMagick.MagickException)
        {
            Log.Error("Background operation failed", e);
            await Dialogs.ShowMessageAsync(Loc["Error_Title"], ErrorMessages.ForFile(e, Document.Title));
            return null;
        }
        finally
        {
            IsBusy = false;
            _busy = null;
        }
    }
    /// <summary>Folder where embedded recordings were extracted; deleted when the tab closes.</summary>
    public string EmbeddedMediaDirectory { get; }

    public override string Header => Document.IsDirty ? $"{Document.Title} •" : Document.Title;

    public abstract string KindLabel { get; }

    public abstract string Summary { get; }

    public abstract string PlaceholderText { get; }

    public string FileText => Document.FilePath ?? Loc["Doc_NotSaved"];

    public string HistoryText => Loc.Format("Doc_History", Document.History.UndoCount, FormatBytes(Document.History.TotalBytes));

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    protected static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };

    protected void Execute(IUndoableCommand command) => Document.History.Execute(command);

    /// <summary>Releases what the tab owns (display caches); called when the tab closes.</summary>
    public virtual void Close()
    {
    }

    public static DocumentViewModel Create(Document document, string embeddedMediaDirectory, IDialogService dialogs) => document switch
    {
        RasterDocument raster => new RasterDocumentViewModel(raster, embeddedMediaDirectory, dialogs),
        VectorDocument vector => new VectorDocumentViewModel(vector, embeddedMediaDirectory, dialogs),
        VideoDocument video => new VideoDocumentViewModel(video, embeddedMediaDirectory, dialogs),
        _ => throw new NotSupportedException(document.GetType().Name),
    };
}

public sealed partial class VectorDocumentViewModel(VectorDocument document, string embeddedMediaDirectory, IDialogService dialogs)
    : DocumentViewModel(document, embeddedMediaDirectory, dialogs)
{
    public ObservableCollection<VectorGroup> Layers => document.Layers;

    public override string KindLabel => Loc["Doc_KindVector"];

    public override string Summary => Loc.Format("Doc_ArtboardFormat", PresetLabel(document.Artboard), document.Artboard.Width, document.Artboard.Height);

    public override string PlaceholderText => Loc["Doc_PlaceholderVector"];

    public static string PresetLabel(Artboard artboard) =>
        Artboard.Presets.Any(p => p.Preset == artboard.Preset) ? Loc["Preset_" + artboard.Preset] : Loc["New_Custom"];

    [RelayCommand]
    private void AddLayer() =>
        Execute(new InsertItemCommand<VectorGroup>(Layers, Layers.Count, new VectorGroup(Loc.Format("Doc_LayerN", Layers.Count + 1)), "Doc_AddLayer"));
}

public sealed partial class VideoDocumentViewModel(VideoDocument document, string embeddedMediaDirectory, IDialogService dialogs)
    : DocumentViewModel(document, embeddedMediaDirectory, dialogs)
{
    public ObservableCollection<Track> Tracks => document.Tracks;

    public override string KindLabel => Loc["Doc_KindVideo"];

    public override string Summary => Loc.Format("Doc_VideoFormat", document.Settings.Width, document.Settings.Height, document.Settings.FramesPerSecond);

    public override string PlaceholderText => Loc["Doc_PlaceholderVideo"];

    [RelayCommand]
    private void AddVideoTrack()
    {
        var count = Tracks.Count(t => t.Kind == TrackKind.Video);
        var index = Tracks.ToList().FindLastIndex(t => t.Kind == TrackKind.Video) + 1;
        Execute(new InsertItemCommand<Track>(Tracks, index, new Track(TrackKind.Video, Loc.Format("Doc_VideoTrackN", count + 1)), "Doc_AddVideoTrack"));
    }

    [RelayCommand]
    private void AddAudioTrack()
    {
        var count = Tracks.Count(t => t.Kind == TrackKind.Audio);
        Execute(new InsertItemCommand<Track>(Tracks, Tracks.Count, new Track(TrackKind.Audio, Loc.Format("Doc_AudioTrackN", count + 1)), "Doc_AddAudioTrack"));
    }
}
