using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.ViewModels;

/// <summary>
/// A row of the layers panel. It stays the same when a change replaces the layer by its new version, so the list keeps
/// its place and its selection.
/// </summary>
public sealed partial class LayerRow(RasterItem item) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpanded), nameof(Arrow))]
    public partial RasterItem Item { get; set; } = item;

    public bool IsFolder => Item is RasterFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Indent))]
    public partial int Depth { get; set; }

    public Thickness Indent => new(Depth * 14, 0, 0, 0);

    /// <summary>Of a folder: what it has inside is listed.</summary>
    public bool IsExpanded => Item is RasterFolder { IsCollapsed: false };

    public string Arrow => IsExpanded ? "ChevronDown" : "ChevronRight";

    /// <summary>A small picture of what it has; null until it is ready.</summary>
    [ObservableProperty]
    public partial PixelBuffer? Thumbnail { get; set; }

    /// <summary>Where something being dragged over this row would go; null when it is not over it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DropsAbove), nameof(DropsBelow), nameof(DropsInside))]
    public partial DropPlace? Drop { get; set; }

    public bool DropsAbove => Drop == DropPlace.Above;

    public bool DropsBelow => Drop == DropPlace.Below;

    public bool DropsInside => Drop == DropPlace.Inside;

    public void ExpandedChanged()
    {
        OnPropertyChanged(nameof(IsExpanded));
        OnPropertyChanged(nameof(Arrow));
    }
}
