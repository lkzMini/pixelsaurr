using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.ViewModels;

public enum RasterBackground
{
    White,
    Transparent,
    Black,
}

public sealed partial class NewDocumentViewModel : ObservableObject
{
    public NewDocumentViewModel(DocumentKind kind)
    {
        var loc = Localizer.Instance;
        Kind = kind;
        (Title, Name) = kind switch
        {
            DocumentKind.Raster => (loc["New_TitleRaster"], loc["Doc_UntitledRaster"]),
            DocumentKind.Vector => (loc["New_TitleVector"], loc["Doc_UntitledVector"]),
            _ => (loc["New_TitleVideo"], loc["Doc_UntitledVideo"]),
        };
        Backgrounds = [new(RasterBackground.White, loc["New_BgWhite"]), new(RasterBackground.Transparent, loc["New_BgTransparent"]), new(RasterBackground.Black, loc["New_BgBlack"])];
        Background = Backgrounds[0];
        Artboards = [.. Artboard.Presets.Select(a => new Choice<Artboard?>(a, loc["Preset_" + a.Preset])), new Choice<Artboard?>(null, loc["New_Custom"])];
        SelectedArtboard = Artboards[0];
        VideoPresets = [new(VideoSettings.Default, loc["Preset_Video1080"]), new(new VideoSettings(1280, 720, Core.Timeline.FrameRate.Fps30), loc["Preset_Video720"])];
        VideoPreset = VideoPresets[0];
    }

    public event EventHandler<Document?>? CloseRequested;

    public DocumentKind Kind { get; }

    public string Title { get; }

    public bool IsRaster => Kind == DocumentKind.Raster;

    public bool IsVector => Kind == DocumentKind.Vector;

    public bool IsVideo => Kind == DocumentKind.Video;

    public bool ShowSize => IsRaster || (IsVector && SelectedArtboard.Value is null);

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial decimal Width { get; set; } = 1920;

    [ObservableProperty]
    public partial decimal Height { get; set; } = 1080;

    public IReadOnlyList<Choice<RasterBackground>> Backgrounds { get; }

    [ObservableProperty]
    public partial Choice<RasterBackground> Background { get; set; }

    public IReadOnlyList<Choice<Artboard?>> Artboards { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSize))]
    public partial Choice<Artboard?> SelectedArtboard { get; set; }

    public IReadOnlyList<Choice<VideoSettings>> VideoPresets { get; }

    [ObservableProperty]
    public partial Choice<VideoSettings> VideoPreset { get; set; }

    public IReadOnlyList<double> FrameRates { get; } = [23.976, 24, 25, 29.97, 30, 50, 60];

    [ObservableProperty]
    public partial double FrameRate { get; set; } = 30;

    public Document CreateDocument()
    {
        var loc = Localizer.Instance;
        var name = string.IsNullOrWhiteSpace(Name) ? Title : Name.Trim();
        var width = (int)Math.Clamp(Width, 1, 30_000);
        var height = (int)Math.Clamp(Height, 1, 30_000);
        return Kind switch
        {
            DocumentKind.Raster => RasterDocument.CreateBlank(name, width, height, loc["Doc_BackgroundLayer"], Background.Value switch
            {
                RasterBackground.White => (B: 255, G: 255, R: 255, A: 255),
                RasterBackground.Black => (B: 0, G: 0, R: 0, A: 255),
                _ => null,
            }),
            DocumentKind.Vector => VectorDocument.CreateBlank(name, SelectedArtboard.Value ?? new Artboard("Custom", width, height), loc.Format("Doc_LayerN", 1)),
            _ => VideoDocument.CreateBlank(name, VideoPreset.Value with { FrameRate = Core.Timeline.FrameRate.FromDouble(FrameRate) }, loc.Format("Doc_VideoTrackN", 1), loc.Format("Doc_AudioTrackN", 1)),
        };
    }

    [RelayCommand]
    private void Create() => CloseRequested?.Invoke(this, CreateDocument());

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, null);
}

public sealed record ShortcutRow(string Description, string Gesture);

public sealed record ShortcutGroup(string Name, IReadOnlyList<ShortcutRow> Rows);

public sealed class ShortcutsViewModel
{
    public IReadOnlyList<ShortcutGroup> Groups { get; } = ShortcutCatalog.All
        .GroupBy(s => s.GroupKey)
        .Select(g => new ShortcutGroup(
            Localizer.Instance[g.Key],
            [.. g.GroupBy(s => s.DescriptionKey).Select(d => new ShortcutRow(
                Localizer.Instance[d.Key].TrimEnd('…'),
                string.Join("  /  ", d.Select(s => s.Gesture.ToString("p", null)))))]))
        .Append(new ShortcutGroup(
            Localizer.Instance["Shortcuts_GroupTools"],
            [.. ShortcutCatalog.ImageCanvas.Select(k => new ShortcutRow(Localizer.Instance[k.DescriptionKey], k.Keys))]))
        .Append(new ShortcutGroup(
            Localizer.Instance["Shortcuts_GroupVectorTools"],
            [.. ShortcutCatalog.VectorCanvas.Select(k => new ShortcutRow(Localizer.Instance[k.DescriptionKey], k.Keys))]))
        .Append(new ShortcutGroup(
            Localizer.Instance["Shortcuts_GroupVideoKeys"],
            [.. ShortcutCatalog.VideoEditor.Select(k => new ShortcutRow(Localizer.Instance[k.DescriptionKey], k.Keys))]))
        .ToList();
}

public sealed partial class RecoveryItemViewModel(RecoverableDocument document) : ObservableObject
{
    public RecoverableDocument Document => document;

    public string Title => document.Info.Title;

    public string Details => string.Join("  ·  ",
        document.Info.Kind switch
        {
            DocumentKind.Raster => Localizer.Instance["Doc_KindRaster"],
            DocumentKind.Vector => Localizer.Instance["Doc_KindVector"],
            _ => Localizer.Instance["Doc_KindVideo"],
        },
        Localizer.Instance.Format("Recovery_SavedAt", document.Info.SavedAt.ToLocalTime().ToString("g", Localizer.Instance.Culture)),
        document.Info.OriginalPath ?? Localizer.Instance["Recovery_NeverSaved"]);

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}

public sealed partial class RecoveryViewModel(IReadOnlyList<RecoverableDocument> documents) : ObservableObject
{
    public IReadOnlyList<RecoveryItemViewModel> Items { get; } = [.. documents.Select(d => new RecoveryItemViewModel(d))];

    public event EventHandler<IReadOnlyList<RecoverableDocument>>? CloseRequested;

    [RelayCommand]
    private void Recover() => CloseRequested?.Invoke(this, [.. Items.Where(i => i.IsSelected).Select(i => i.Document)]);

    [RelayCommand]
    private void DiscardAll() => CloseRequested?.Invoke(this, []);
}
