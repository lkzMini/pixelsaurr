using System.ComponentModel;
using Avalonia.Threading;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.Services;

/// <summary>
/// Keeps what the screen shows of a document in sync with its layers: the tiles of the image and, while something
/// changes in all of it, the live view, which takes their place until they are ready. Owned by the document's
/// view model, so the cache survives tab switches and is released when the tab closes.
/// </summary>
public sealed class RasterDisplay : IDisposable
{
    /// <summary>The tiles are made again when the changes stop for this long (tests shorten it).</summary>
    internal TimeSpan SettleDelay { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>What the live view keeps to be quick is freed this long after it was last used.</summary>
    private static readonly TimeSpan ForgetDelay = TimeSpan.FromSeconds(5);

    /// <summary>A change of this many pixels takes several batches of tiles.</summary>
    private const long LargeChange = 1_000_000;

    private readonly List<RasterItem> _watched = [];
    private IDisposable? _settling;
    private IDisposable? _forgetting;
    private PixelRect _visible;
    private double _zoom;
    private bool _redrawPosted;
    private IReadOnlyCollection<RasterItem> _preview = [];
    private SKMatrix _previewMatrix = SKMatrix.Identity;
    private bool _refreshPosted;
    private bool _disposed;

    public RasterDisplay(RasterDocument document)
    {
        Document = document;
        document.Arranged += OnArranged;
        document.PixelsChanged += OnPixelsChanged;
        document.PropertyChanged += OnDocumentPropertyChanged;
        Cache.Failed += (_, ex) => Log.Error("Compositing the image", ex);
        Cache.TilesReady += (_, _) => PostRedraw();
        Live.Ready += (_, _) => PostRedraw();
        Live.Failed += (_, ex) => Log.Error("Compositing the live view", ex);
        Refresh();
    }

    public RasterDocument Document { get; }

    public CompositeTileCache Cache { get; } = new();

    public LiveView Live { get; } = new();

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

    private void OnPixelsChanged(object? sender, PixelsChangedEventArgs e)
    {
        var rect = (e.Item as RasterLayer)?.Effects is { } effects ? e.Rect.Inflate(effects.Reach()) : e.Rect;
        if (rect.Intersect(_visible).Area >= LargeChange || Live.IsActive)
        {
            PostRefresh();
        }
        else
        {
            Cache.Invalidate(rect);
        }
    }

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
            if (_disposed)
            {
                return;
            }

            if (_visible.IsEmpty)
            {
                Refresh();
                return;
            }

            Watch();
            ShowLive();
            Settle();
        }, DispatcherPriority.Render);
    }

    private void ShowLive()
    {
        _forgetting?.Dispose();
        Live.Show(States(Document.Tree, false), Document.Width, Document.Height, _visible, _zoom);
    }

    /// <summary>Makes the tiles once nothing changes for a moment. A preview has none.</summary>
    private void Settle()
    {
        _settling?.Dispose();
        _settling = _preview.Count > 0 ? null : DispatcherTimer.RunOnce(() =>
        {
            _settling = null;
            if (Live.IsStarting)
            {
                // The tiles would be seen changing in batches, as nothing covers them yet.
                Settle();
                return;
            }

            Cache.SetLayers(LayerState.Of(Document.Tree), Document.Width, Document.Height);
        }, SettleDelay, DispatcherPriority.Background);
    }

    /// <summary>What part of the image is on the screen, and how large.</summary>
    public void SetView(PixelRect visible, double zoom)
    {
        if (visible == _visible && zoom == _zoom)
        {
            return;
        }

        (_visible, _zoom) = (visible, zoom);
        Cache.SetVisible(visible);
        if (Live.IsActive)
        {
            ShowLive();
        }
    }

    /// <summary>Re-reads the layer stack now (tests call it directly).</summary>
    public void Refresh()
    {
        Watch();
        Cache.SetLayers(LayerState.Of(Document.Tree), Document.Width, Document.Height);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Watch()
    {
        foreach (var item in _watched)
        {
            item.PropertyChanged -= OnLayerPropertyChanged;
        }

        _watched.Clear();
        _watched.AddRange(Document.Tree.All().Select(n => n.Item));
        foreach (var item in _watched)
        {
            item.PropertyChanged += OnLayerPropertyChanged;
        }
    }

    private LayerState[] States(IReadOnlyList<LayerNode> tree, bool isMoving) =>
    [
        .. tree.SelectMany<LayerNode, LayerState>(node =>
        {
            var moves = isMoving || _preview.Contains(node.Item);
            SKMatrix? transform = moves ? _previewMatrix : null;
            return node.Item switch
            {
                RasterFolder folder => [new FolderState(folder, States(node.Children, moves)) { Transform = transform }],
                RasterLayer layer => moves ? LayerPieces.States(layer).Select(s => s with { Transform = transform }) : [LayerState.Of(layer)],
                _ => [],
            };
        }),
    ];

    /// <summary>Shows layers and folders in another place while they are dragged (none ends the preview).</summary>
    public void SetPreview(IReadOnlyCollection<RasterItem> items, SKMatrix matrix)
    {
        if (items.SequenceEqual(_preview) && matrix == _previewMatrix)
        {
            return;
        }

        (_preview, _previewMatrix) = (items, matrix);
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
            if (_disposed)
            {
                return;
            }

            if (Live.IsActive && _settling is null && _preview.Count == 0 && !_refreshPosted && Cache.IsVisibleReady)
            {
                Live.Hide();
                _forgetting = DispatcherTimer.RunOnce(Live.Forget, ForgetDelay);
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }, DispatcherPriority.Render);
    }

    public void Dispose()
    {
        _disposed = true;
        Document.Arranged -= OnArranged;
        Document.PixelsChanged -= OnPixelsChanged;
        Document.PropertyChanged -= OnDocumentPropertyChanged;
        foreach (var layer in _watched)
        {
            layer.PropertyChanged -= OnLayerPropertyChanged;
        }

        _settling?.Dispose();
        _forgetting?.Dispose();
        Live.Dispose();
        Cache.Dispose();
    }
}
