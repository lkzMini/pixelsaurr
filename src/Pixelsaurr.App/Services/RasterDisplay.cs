using System.ComponentModel;
using Avalonia.Threading;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.Services;

/// <summary>
/// Keeps a document's <see cref="CompositeTileCache"/> in sync with its layers. Owned by the document's
/// view model, so the cache survives tab switches and is released when the tab closes.
/// </summary>
public sealed class RasterDisplay : IDisposable
{
    private readonly List<RasterItem> _watched = [];
    private bool _redrawPosted;
    private IReadOnlyCollection<RasterItem> _preview = [];
    private (int X, int Y) _previewOffset;
    private bool _refreshPosted;

    public RasterDisplay(RasterDocument document)
    {
        Document = document;
        document.Arranged += OnArranged;
        document.PixelsChanged += OnPixelsChanged;
        document.PropertyChanged += OnDocumentPropertyChanged;
        Cache.Failed += (_, ex) => Log.Error("Compositing the image", ex);
        Cache.TilesReady += (_, _) => PostRedraw();
        Refresh();
    }

    public RasterDocument Document { get; }

    public CompositeTileCache Cache { get; } = new();

    /// <summary>Size of the canvas control showing this document (for "fit to screen").</summary>
    public (double Width, double Height) ViewSize { get; set; }

    /// <summary>The image needs repainting (raised on the UI thread).</summary>
    public event EventHandler? Changed;

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RasterDocument.Width) or nameof(RasterDocument.Height))
        {
            PostRefresh();
        }
    }

    private void OnArranged(object? sender, EventArgs e) => PostRefresh();

    private void OnLayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RasterItem.IsVisible) or nameof(RasterItem.Opacity) or nameof(RasterItem.BlendMode)
            or nameof(RasterItem.Mask) or nameof(RasterItem.IsMaskOn) or nameof(RasterLayer.Effects))
        {
            PostRefresh();
        }
    }

    private void OnPixelsChanged(object? sender, PixelsChangedEventArgs e) => Cache.Invalidate((e.Item as RasterLayer)?.Effects is { } effects ? e.Rect.Inflate(effects.Reach()) : e.Rect);

    /// <summary>Coalesces the changes of one operation (size, arrangement, properties).</summary>
    private void PostRefresh()
    {
        if (_refreshPosted)
        {
            return;
        }

        _refreshPosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshPosted = false;
            Refresh();
        }, DispatcherPriority.Render);
    }

    /// <summary>Re-reads the layer stack now (tests call it directly).</summary>
    public void Refresh()
    {
        foreach (var layer in _watched)
        {
            layer.PropertyChanged -= OnLayerPropertyChanged;
        }

        _watched.Clear();
        _watched.AddRange(Document.Tree.All().Select(n => n.Item));
        foreach (var layer in _watched)
        {
            layer.PropertyChanged += OnLayerPropertyChanged;
        }

        Cache.SetLayers(States(Document.Tree, false), Document.Width, Document.Height);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private LayerState[] States(IReadOnlyList<LayerNode> tree, bool isMoving) =>
    [
        .. tree.SelectMany<LayerNode, LayerState>(node =>
        {
            var moves = isMoving || _preview.Contains(node.Item);
            var (dx, dy) = moves ? _previewOffset : (0, 0);
            return node.Item switch
            {
                RasterFolder folder => [new FolderState(folder, States(node.Children, moves)) { OffsetX = dx, OffsetY = dy }],
                RasterLayer layer => moves ? LayerPieces.States(layer, dx, dy) : [LayerState.Of(layer)],
                _ => [],
            };
        }),
    ];

    /// <summary>Shows layers and folders shifted while the move tool drags them (none ends the preview).</summary>
    public void SetPreviewOffset(IReadOnlyCollection<RasterItem> items, int dx, int dy)
    {
        if (items.SequenceEqual(_preview) && (dx, dy) == _previewOffset)
        {
            return;
        }

        _preview = items;
        _previewOffset = (dx, dy);
        PostRefresh();
    }

    /// <summary>Another picture to see instead of the image, to compare them.</summary>
    public SKImage? Before
    {
        get;
        set
        {
            field = value;
            RequestRedraw();
        }
    }

    /// <summary>Degrees that the image is seen turned around its centre, while it is being straightened.</summary>
    public double PreviewAngle
    {
        get;
        set
        {
            field = value;
            RequestRedraw();
        }
    }

    public bool HasPreview => _preview.Count > 0;

    /// <summary>Repaints the canvas without recompositing (tool overlays changed).</summary>
    public void RequestRedraw() => PostRedraw();

    private void PostRedraw()
    {
        if (_redrawPosted)
        {
            return;
        }

        _redrawPosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _redrawPosted = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }, DispatcherPriority.Render);
    }

    public void Dispose()
    {
        Document.Arranged -= OnArranged;
        Document.PixelsChanged -= OnPixelsChanged;
        Document.PropertyChanged -= OnDocumentPropertyChanged;
        foreach (var layer in _watched)
        {
            layer.PropertyChanged -= OnLayerPropertyChanged;
        }

        Cache.Dispose();
    }
}
