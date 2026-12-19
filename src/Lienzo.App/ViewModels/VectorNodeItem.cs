using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Lienzo.Core.Vector;

namespace Lienzo.App.ViewModels;

/// <summary>Row of the layers and objects tree: wraps a node and lists its children top first, like the stacking order.</summary>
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
