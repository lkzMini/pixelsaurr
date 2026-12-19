using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Threading;
using Lienzo.Core.Documents;
using Lienzo.Imaging;

namespace Lienzo.App.Services;

/// <summary>
/// Keeps a document's <see cref="CompositeTileCache"/> in sync with its layers. Owned by the document's
/// view model, so the cache survives tab switches and is released when the tab closes.
/// </summary>
public sealed class RasterDisplay : IDisposable
{
    private readonly List<RasterLayer> _watched = [];
    private bool _redrawPosted;
    private bool _refreshPosted;

    public RasterDisplay(RasterDocument document)
    {
        Document = document;
        document.Layers.CollectionChanged += OnLayersChanged;
        document.PixelsChanged += OnPixelsChanged;
        document.PropertyChanged += OnDocumentPropertyChanged;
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
        if (e.PropertyName is nameof(RasterLayer.IsVisible) or nameof(RasterLayer.Opacity) or nameof(RasterLayer.BlendMode))
        {
            PostRefresh();
        }
    }

    private void OnPixelsChanged(object? sender, PixelsChangedEventArgs e) => Cache.Invalidate(e.Rect);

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

        Cache.SetLayers(Document.Layers.Select(LayerState.Of).ToArray(), Document.Width, Document.Height);
        Changed?.Invoke(this, EventArgs.Empty);
    }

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
