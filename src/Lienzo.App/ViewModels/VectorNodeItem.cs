using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using Lienzo.Core.Vector;

namespace Lienzo.App.ViewModels;

/// <summary>
/// Node of the layers and objects tree: wraps a node and lists its children top first, like the stacking order.
/// The panel shows it as one row of a flat, virtualized list (<see cref="VectorDocumentViewModel.Rows"/>), indented
/// by <see cref="Depth"/>.
/// </summary>
public sealed partial class VectorNodeItem : ObservableObject
{
    public VectorNodeItem(VectorNode node, bool isLayer)
    {
        Node = node;
        IsLayer = isLayer;
        IsExpanded = isLayer;
        node.PropertyChanged += OnNodeChanged;
    }

    public VectorNode Node { get; }

    public bool IsLayer { get; }

    public ObservableCollection<VectorNodeItem> Children { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>Raised when the row is expanded or collapsed, so the visible rows are rebuilt.</summary>
    public event EventHandler? ExpandedChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Indent))]
    public partial int Depth { get; set; }

    [ObservableProperty]
    public partial bool HasChildren { get; set; }

    public Thickness Indent => new(Depth * 14, 0, 0, 0);

    public string Arrow => IsExpanded ? "▾" : "▸";

    public string Name => Node.Name;

    public bool IsVisible => Node.IsVisible;

    public bool IsLocked => Node.IsLocked;

    public string Glyph => Node switch
    {
        VectorGroup when IsLayer => "▤",
        VectorGroup => "⧉",
        VectorShape { Geometry: RectangleGeometry } => "▭",
        VectorShape { Geometry: EllipseGeometry } => "◯",
        VectorShape { Geometry: LineGeometry } => "╱",
        VectorShape { Geometry: PolygonGeometry { IsStar: true } } => "☆",
        VectorShape { Geometry: PolygonGeometry } => "⬠",
        VectorShape { Geometry: TextGeometry } => "T",
        VectorShape { Geometry: ImageGeometry } => "▣",
        _ => "✎",
    };

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(Arrow));
        ExpandedChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(VectorNode.Name):
                OnPropertyChanged(nameof(Name));
                break;
            case nameof(VectorNode.IsVisible):
                OnPropertyChanged(nameof(IsVisible));
                break;
            case nameof(VectorNode.IsLocked):
                OnPropertyChanged(nameof(IsLocked));
                break;
            case nameof(VectorShape.Geometry):
                OnPropertyChanged(nameof(Glyph));
                break;
        }
    }

    public void Detach() => Node.PropertyChanged -= OnNodeChanged;
}
