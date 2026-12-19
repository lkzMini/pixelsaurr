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
    protected DocumentViewModel(Document document, string embeddedMediaDirectory)
    {
        Document = document;
        EmbeddedMediaDirectory = embeddedMediaDirectory;
        document.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
        document.History.Changed += (_, _) => OnPropertyChanged(nameof(HistoryText));
    }

    public Document Document { get; }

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

    public static DocumentViewModel Create(Document document, string embeddedMediaDirectory) => document switch
    {
        RasterDocument raster => new RasterDocumentViewModel(raster, embeddedMediaDirectory),
        VectorDocument vector => new VectorDocumentViewModel(vector, embeddedMediaDirectory),
        VideoDocument video => new VideoDocumentViewModel(video, embeddedMediaDirectory),
        _ => throw new NotSupportedException(document.GetType().Name),
    };
}

public sealed partial class RasterDocumentViewModel(RasterDocument document, string embeddedMediaDirectory)
    : DocumentViewModel(document, embeddedMediaDirectory)
{
    public RasterDocument Raster => document;

    public ObservableCollection<RasterLayer> Layers => document.Layers;

    public override string KindLabel => Loc["Doc_KindRaster"];

    public override string Summary => Loc.Format("Doc_SizePx", document.Width, document.Height);

    public override string PlaceholderText => Loc["Doc_PlaceholderRaster"];

    [RelayCommand]
    private void AddLayer()
    {
        var layer = new RasterLayer(Loc.Format("Doc_LayerN", Layers.Count + 1), new PixelBuffer(document.Width, document.Height));
        Execute(new InsertItemCommand<RasterLayer>(Layers, Layers.Count, layer, "Doc_AddLayer", layer.Pixels.ByteCount));
    }
}

public sealed partial class VectorDocumentViewModel(VectorDocument document, string embeddedMediaDirectory)
    : DocumentViewModel(document, embeddedMediaDirectory)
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

public sealed partial class VideoDocumentViewModel(VideoDocument document, string embeddedMediaDirectory)
    : DocumentViewModel(document, embeddedMediaDirectory)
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
