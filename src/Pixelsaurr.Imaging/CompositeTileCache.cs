using System.Runtime.InteropServices;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>
/// Display cache of the composited image, one <see cref="SKImage"/> per 256 × 256 tile.
/// Invalidated tiles are recomposited on a background thread (visible ones first) while the old
/// tile keeps being drawn, so painting and slider drags never block the UI thread.
/// </summary>
public sealed class CompositeTileCache : IDisposable
{
    private const int BatchSize = 16;

    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _worker;
    private TileGrid _grid;
    private SKImage?[] _tiles;
    private bool[] _dirty;
    private bool[] _shared;
    private bool[] _rendering;
    private IReadOnlyList<LayerState> _layers = [];
    private PixelRect _visible;
    private int _inFlight;
    private bool _disposed;

    public CompositeTileCache()
    {
        _grid = new TileGrid(1, 1);
        _tiles = new SKImage?[1];
        _dirty = new bool[1];
        _shared = new bool[1];
        _rendering = new bool[1];
        _worker = Task.Factory.StartNew(Work, TaskCreationOptions.LongRunning).Unwrap();
    }

    /// <summary>Raised on the worker thread when some tiles could not be composited; they keep what they showed.</summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>Raised on the worker thread after a batch of tiles was replaced.</summary>
    public event EventHandler? TilesReady;

    public TileGrid Grid
    {
        get
        {
            lock (_lock)
            {
                return _grid;
            }
        }
    }

    /// <summary>Bytes held by the composited tiles (for diagnostics).</summary>
    public long CachedBytes
    {
        get
        {
            lock (_lock)
            {
                return _tiles.Where((t, i) => t is not null && !_shared[i]).Sum(t => (long)t!.Width * t.Height * 4);
            }
        }
    }

    /// <summary>Tiles waiting to be composited or being composited now (for tests and diagnostics).</summary>
    public int PendingTiles
    {
        get
        {
            lock (_lock)
            {
                return _dirty.Count(d => d) + _inFlight;
            }
        }
    }

    /// <summary>The tiles on the screen show what the image is now.</summary>
    public bool IsVisibleReady
    {
        get
        {
            lock (_lock)
            {
                return !_grid.TilesIn(_visible).Any(i => _dirty[i] || _rendering[i]);
            }
        }
    }

    /// <summary>New layer stack (structure, visibility, opacity, mode or size changed): everything is recomposited.</summary>
    public void SetLayers(IReadOnlyList<LayerState> layers, int width, int height)
    {
        lock (_lock)
        {
            _layers = layers;
            var grid = new TileGrid(width, height);
            if (grid != _grid)
            {
                foreach (var tile in _tiles)
                {
                    tile?.Dispose();
                }

                _grid = grid;
                _tiles = new SKImage?[grid.Count];
                _dirty = new bool[grid.Count];
                _shared = new bool[grid.Count];
                _rendering = new bool[grid.Count];
            }

            Array.Fill(_dirty, true);
        }

        _signal.Release();
    }

    /// <summary>Pixels changed in place inside <paramref name="rect"/>.</summary>
    public void Invalidate(PixelRect rect)
    {
        lock (_lock)
        {
            foreach (var index in _grid.TilesIn(rect))
            {
                _dirty[index] = true;
            }
        }

        _signal.Release();
    }

    /// <summary>Area currently on screen, composited first.</summary>
    public void SetVisible(PixelRect rect)
    {
        lock (_lock)
        {
            _visible = rect;
        }
    }

    /// <summary>Draws the tiles intersecting <paramref name="area"/>; <paramref name="canvas"/> must already map image pixels.</summary>
    public void Draw(SKCanvas canvas, PixelRect area, SKSamplingOptions sampling)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        lock (_lock)
        {
            foreach (var index in _grid.TilesIn(area))
            {
                if (_tiles[index] is { } image)
                {
                    var r = _grid.TileRect(index);
                    canvas.DrawImage(image, SKRect.Create(r.X, r.Y, r.Width, r.Height), sampling);
                }
            }
        }
    }

    /// <summary>Waits until every dirty tile was composited (tests and benchmarks).</summary>
    public async Task WhenIdleAsync(CancellationToken cancellationToken = default)
    {
        while (PendingTiles > 0)
        {
            await Task.Delay(2, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task Work()
    {
        var token = _shutdown.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _signal.WaitAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (!token.IsCancellationRequested && TakeBatch() is { Count: > 0 } batch)
            {
                var results = new SKImage?[batch.Count];
                var shared = new bool[batch.Count];
                Exception? failure = null;
                try
                {
                    Parallel.For(0, batch.Count, i =>
                    {
                        if (SharedLayer(batch[i].Layers, batch[i].Grid) is { } layer)
                        {
                            results[i] = Share(layer, batch[i].Rect);
                            shared[i] = true;
                        }
                        else
                        {
                            results[i] = Render(batch[i].Layers, batch[i].Rect);
                        }
                    });
                }
                catch (AggregateException ex)
                {
                    // The worker has to outlive a tile that fails, or the image would stop changing on screen.
                    failure = ex;
                }

                lock (_lock)
                {
                    _inFlight -= batch.Count;
                    for (var i = 0; i < batch.Count; i++)
                    {
                        if (batch[i].Grid == _grid)
                        {
                            _rendering[batch[i].Index] = false;
                        }

                        if (results[i] is null)
                        {
                            continue;
                        }

                        if (batch[i].Grid == _grid)
                        {
                            _tiles[batch[i].Index]?.Dispose();
                            _tiles[batch[i].Index] = results[i];
                            _shared[batch[i].Index] = shared[i];
                        }
                        else
                        {
                            results[i]?.Dispose();
                        }
                    }
                }

                if (failure is not null)
                {
                    Failed?.Invoke(this, failure);
                }

                TilesReady?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private List<(int Index, PixelRect Rect, TileGrid Grid, IReadOnlyList<LayerState> Layers)> TakeBatch()
    {
        var batch = new List<(int, PixelRect, TileGrid, IReadOnlyList<LayerState>)>(BatchSize);
        lock (_lock)
        {
            foreach (var index in _grid.TilesIn(_visible).Concat(Enumerable.Range(0, _dirty.Length)))
            {
                if (_dirty[index])
                {
                    _dirty[index] = false;
                    _rendering[index] = true;
                    batch.Add((index, _grid.TileRect(index), _grid, _layers));
                    if (batch.Count == BatchSize)
                    {
                        break;
                    }
                }
            }

            _inFlight += batch.Count;
        }

        return batch;
    }

    /// <summary>
    /// When only one layer is visible, fully opaque, unshifted and as large as the canvas, the composite over a
    /// transparent backdrop is that layer itself (true for every blend mode), so the tile can point at its pixels.
    /// </summary>
    private static PixelBuffer? SharedLayer(IReadOnlyList<LayerState> layers, TileGrid grid)
    {
        var visible = layers.Where(l => !l.IsNothing).Take(2).ToList();
        if (visible is [FolderState { IsOpen: true } folder])
        {
            return SharedLayer(folder.Children, grid);
        }

        return visible is [{ Opacity: >= 1, OffsetX: 0, OffsetY: 0, Mask: null, Effects: null, Pixels: { IsPinned: true } pixels }]
            && pixels.Width == grid.ImageWidth && pixels.Height == grid.ImageHeight
            ? pixels
            : null;
    }

    /// <summary>A tile image over the layer's own pinned memory; the release callback keeps the buffer alive.</summary>
    private static SKImage Share(PixelBuffer pixels, PixelRect rect)
    {
        var address = Marshal.UnsafeAddrOfPinnedArrayElement(pixels.Pixels, (rect.Y * pixels.Stride) + (rect.X * PixelBuffer.BytesPerPixel));
        var info = new SKImageInfo(rect.Width, rect.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var pixmap = new SKPixmap(info, address, pixels.Stride);
        return SKImage.FromPixels(pixmap, static (_, context) => GC.KeepAlive(context), pixels)
            ?? throw new InvalidOperationException("Could not share the layer pixels.");
    }

    private static SKImage Render(IReadOnlyList<LayerState> layers, PixelRect rect)
    {
        var bitmap = new SKBitmap(new SKImageInfo(rect.Width, rect.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            Compositor.Composite(layers, rect, canvas);
        }

        bitmap.SetImmutable();
        var image = SKImage.FromBitmap(bitmap);
        bitmap.Dispose();
        return image;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdown.Cancel();
        try
        {
            _worker.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        lock (_lock)
        {
            foreach (var tile in _tiles)
            {
                tile?.Dispose();
            }

            _tiles = [];
            _dirty = [];
        }

        _signal.Dispose();
        _shutdown.Dispose();
    }
}
