using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

/// <summary>
/// Undo step for in-place pixel edits (brush, eraser, fill, filters on a selection…).
/// Stores only the tiles that were touched, before and after the edit.
/// </summary>
public sealed class PixelEditCommand : IUndoableCommand
{
    private readonly RasterDocument _document;
    private readonly RasterLayer _layer;
    private readonly PixelBuffer _buffer;
    private readonly TileGrid _grid;
    private readonly Dictionary<int, byte[]> _before;
    private readonly Dictionary<int, byte[]> _after;
    private readonly long _versionBefore;
    private readonly long _versionAfter;

    internal PixelEditCommand(RasterDocument document, RasterLayer layer, PixelBuffer buffer, TileGrid grid,
        Dictionary<int, byte[]> before, Dictionary<int, byte[]> after, long versionBefore, string description)
    {
        _document = document;
        _layer = layer;
        _buffer = buffer;
        _grid = grid;
        _before = before;
        _after = after;
        (_versionBefore, _versionAfter) = (versionBefore, buffer.Version);
        Description = description;
        EstimatedBytes = before.Values.Sum(b => (long)b.Length) + after.Values.Sum(a => (long)a.Length);
    }

    public string Description { get; }

    public long EstimatedBytes { get; }

    /// <summary>
    /// Undo step for an edit already done inside <paramref name="rect"/>, given a copy of that region from before
    /// the edit (<paramref name="before"/> is rect-sized). Used by live previews, which keep that copy anyway.
    /// </summary>
    /// <param name="versionBefore">The <see cref="PixelBuffer.Version"/> from before the edit.</param>
    public static PixelEditCommand FromRegion(RasterDocument document, RasterLayer layer, PixelRect rect, PixelBuffer before, long versionBefore, string description)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(before);
        var buffer = layer.Pixels;
        var grid = new TileGrid(buffer.Width, buffer.Height);
        var beforeTiles = new Dictionary<int, byte[]>();
        var afterTiles = new Dictionary<int, byte[]>();
        foreach (var index in grid.TilesIn(rect))
        {
            var tile = grid.TileRect(index);
            var after = PixelCopy.Read(buffer, tile);
            var old = (byte[])after.Clone();
            var overlap = tile.Intersect(rect);
            var rowBytes = overlap.Width * PixelBuffer.BytesPerPixel;
            for (var y = overlap.Y; y < overlap.Bottom; y++)
            {
                Array.Copy(before.Pixels, ((y - rect.Y) * before.Stride) + ((overlap.X - rect.X) * PixelBuffer.BytesPerPixel),
                    old, ((y - tile.Y) * tile.Width * PixelBuffer.BytesPerPixel) + ((overlap.X - tile.X) * PixelBuffer.BytesPerPixel), rowBytes);
            }

            beforeTiles[index] = old;
            afterTiles[index] = after;
        }

        return new PixelEditCommand(document, layer, buffer, grid, beforeTiles, afterTiles, versionBefore, description);
    }

    public int TileCount => _before.Count;

    public PixelRect Bounds => _before.Keys.Aggregate(PixelRect.Empty, (r, i) => r.Union(_grid.TileRect(i)));

    public void Execute() => Apply(_after, _versionAfter);

    public void Undo() => Apply(_before, _versionBefore);

    private void Apply(Dictionary<int, byte[]> tiles, long version)
    {
        foreach (var (index, data) in tiles)
        {
            PixelCopy.Write(_buffer, _grid.TileRect(index), data);
        }

        _document.NotifyPixelsChanged(_layer, Bounds, version);
    }
}

/// <summary>
/// Collects the "before" state of each tile the first time an edit touches it,
/// so the edit can be done directly on the layer and recorded afterwards.
/// </summary>
public sealed class PixelEditRecorder
{
    private readonly RasterDocument _document;
    private readonly RasterLayer _layer;
    private readonly PixelBuffer _buffer;
    private readonly TileGrid _grid;
    private readonly Dictionary<int, byte[]> _before = [];
    private readonly long _versionBefore;

    public PixelEditRecorder(RasterDocument document, RasterLayer layer)
    {
        _document = document;
        _layer = layer;
        _buffer = layer.Pixels;
        _versionBefore = _buffer.Version;
        _grid = new TileGrid(_buffer.Width, _buffer.Height);
    }

    public RasterLayer Layer => _layer;

    public TileGrid Grid => _grid;

    /// <summary>Pixels of a touched tile as they were before the edit (tile-sized, row-major BGRA).</summary>
    public byte[] Before(int tileIndex) => _before[tileIndex];

    /// <summary>Part of a row as it was before the edit, touched or not. It must be inside the image.</summary>
    public void ReadBefore(int x, int y, Span<byte> bgra)
    {
        while (!bgra.IsEmpty)
        {
            var index = (y / TileGrid.TileSize * _grid.Columns) + (x / TileGrid.TileSize);
            var tile = _grid.TileRect(index);
            var length = Math.Min((tile.Right - x) * PixelBuffer.BytesPerPixel, bgra.Length);
            var from = _before.TryGetValue(index, out var before)
                ? before.AsSpan((((y - tile.Y) * tile.Width) + x - tile.X) * PixelBuffer.BytesPerPixel, length)
                : _buffer.Pixels.AsSpan((y * _buffer.Stride) + (x * PixelBuffer.BytesPerPixel), length);
            from.CopyTo(bgra);
            bgra = bgra[length..];
            x = tile.Right;
        }
    }

    public PixelRect Touched { get; private set; }

    /// <summary>Call before modifying pixels inside <paramref name="rect"/>.</summary>
    public void Touch(PixelRect rect)
    {
        var clipped = rect.Intersect(_grid.Bounds);
        if (clipped.IsEmpty)
        {
            return;
        }

        _buffer.MarkPainted(clipped);
        foreach (var index in _grid.TilesIn(clipped))
        {
            if (!_before.ContainsKey(index))
            {
                _before[index] = PixelCopy.Read(_buffer, _grid.TileRect(index));
            }
        }

        Touched = Touched.Union(clipped);
    }

    /// <summary>Restores every touched tile (e.g. a cancelled live preview).</summary>
    public void Revert()
    {
        foreach (var (index, data) in _before)
        {
            PixelCopy.Write(_buffer, _grid.TileRect(index), data);
        }

        _document.NotifyPixelsChanged(_layer, Touched, _versionBefore);
        _before.Clear();
        Touched = PixelRect.Empty;
    }

    /// <summary>Builds the undo step from the current pixels; null if nothing was touched.</summary>
    public PixelEditCommand? Finish(string description)
    {
        if (_before.Count == 0)
        {
            return null;
        }

        var after = _before.Keys.ToDictionary(i => i, i => PixelCopy.Read(_buffer, _grid.TileRect(i)));
        return new PixelEditCommand(_document, _layer, _buffer, _grid, new Dictionary<int, byte[]>(_before), after, _versionBefore, description);
    }
}
