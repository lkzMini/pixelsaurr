namespace Pixelsaurr.Core.Raster;

/// <summary>
/// Fixed 256 × 256 tiling of an image. Pixels stay in one contiguous buffer per layer;
/// tiles are the unit for dirty tracking, undo snapshots and the display cache.
/// </summary>
public readonly record struct TileGrid(int ImageWidth, int ImageHeight)
{
    public const int TileSize = 256;

    public int Columns => (ImageWidth + TileSize - 1) / TileSize;

    public int Rows => (ImageHeight + TileSize - 1) / TileSize;

    public int Count => Columns * Rows;

    public PixelRect Bounds => new(0, 0, ImageWidth, ImageHeight);

    public PixelRect TileRect(int index)
    {
        var x = index % Columns * TileSize;
        var y = index / Columns * TileSize;
        return new PixelRect(x, y, Math.Min(TileSize, ImageWidth - x), Math.Min(TileSize, ImageHeight - y));
    }

    /// <summary>Indices of the tiles that intersect <paramref name="rect"/>, row by row.</summary>
    public IEnumerable<int> TilesIn(PixelRect rect)
    {
        var clipped = rect.Intersect(Bounds);
        if (clipped.IsEmpty)
        {
            yield break;
        }

        var firstColumn = clipped.X / TileSize;
        var lastColumn = (clipped.Right - 1) / TileSize;
        var firstRow = clipped.Y / TileSize;
        var lastRow = (clipped.Bottom - 1) / TileSize;
        for (var row = firstRow; row <= lastRow; row++)
        {
            for (var column = firstColumn; column <= lastColumn; column++)
            {
                yield return (row * Columns) + column;
            }
        }
    }
}
