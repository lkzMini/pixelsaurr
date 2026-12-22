using System.Collections.Specialized;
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
    private readonly List<RasterLayer> _watched = [];
    private bool _redrawPosted;
    private RasterLayer? _previewLayer;
    private (int X, int Y) _previewOffset;
    private bool _refreshPosted;

    public RasterDisplay(RasterDocument document)
    {
        Document = document;
        document.Layers.CollectionChanged += OnLayersChanged;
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

    private void OnLayersChanged(object? sender, NotifyCollectionChangedEventArgs e) => PostRefresh();

    private void OnLayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RasterLayer.IsVisible) or nameof(RasterLayer.Opacity) or nameof(RasterLayer.BlendMode)
            or nameof(RasterLayer.Mask) or nameof(RasterLayer.IsMaskOn) or nameof(RasterLayer.Effects))
        {
            PostRefresh();
        }
    }

    private void OnPixelsChanged(object? sender, PixelsChangedEventArgs e) => Cache.Invalidate(e.Layer.Effects is { } effects ? e.Rect.Inflate(effects.Reach()) : e.Rect);

    /// <summary>Coalesces bursts of structural changes (ReplaceLayers adds layers one at a time).</summary>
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
        _watched.AddRange(Document.Layers);
        foreach (var layer in _watched)
        {
            layer.PropertyChanged += OnLayerPropertyChanged;
        }

        Cache.SetLayers(Document.Layers.SelectMany(States).ToArray(), Document.Width, Document.Height);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private IEnumerable<LayerState> States(RasterLayer layer) =>
        layer == _previewLayer ? LayerPieces.States(layer, _previewOffset.X, _previewOffset.Y) : [LayerState.Of(layer)];

    /// <summary>Shows <paramref name="layer"/> shifted while the move tool drags it (null ends the preview).</summary>
    public void SetPreviewOffset(RasterLayer? layer, int dx, int dy)
    {
        if (layer == _previewLayer && (dx, dy) == _previewOffset)
        {
            return;
        }

        _previewLayer = layer;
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

    public bool HasPreview => _previewLayer is not null;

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
        Document.Layers.CollectionChanged -= OnLayersChanged;
        Document.PixelsChanged -= OnPixelsChanged;
        Document.PropertyChanged -= OnDocumentPropertyChanged;
        foreach (var layer in _watched)
        {
            layer.PropertyChanged -= OnLayerPropertyChanged;
        }

        Cache.Dispose();
    }
}
