using System.Globalization;
using System.Text;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>
/// Outline of a mask as SVG path data, along the edges of the pixels that are at least half covered. A mask with a very
/// intricate edge (grass, noise) is outlined in larger steps: the outline is only for looking at.
/// </summary>
public static class MaskOutline
{
    private const int MostCorners = 40_000;

    private static readonly (int X, int Y)[] Steps = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    // Cells ahead of a corner, by direction (right, down, left, up), at the right and at the left of who walks the edge.
    private static readonly (int X, int Y)[] AheadRight = [(0, 0), (-1, 0), (-1, -1), (0, -1)];
    private static readonly (int X, int Y)[] AheadLeft = [(0, -1), (0, 0), (-1, 0), (-1, -1)];

    public static string Trace(byte[] mask, int width, int height, PixelRect bounds)
    {
        ArgumentNullException.ThrowIfNull(mask);
        for (var step = 1; ; step *= 2)
        {
            if (Trace(mask, width, height, bounds, step) is { } outline)
            {
                return outline;
            }
        }
    }

    private static string? Trace(byte[] mask, int width, int height, PixelRect bounds, int step)
    {
        var (columns, rows) = ((bounds.Width + step - 1) / step, (bounds.Height + step - 1) / step);
        bool Inside(int x, int y) => x >= 0 && y >= 0 && x < columns && y < rows
            && mask[(Math.Min(height - 1, bounds.Y + (y * step) + (step / 2)) * width) + Math.Min(width - 1, bounds.X + (x * step) + (step / 2))] >= 128;

        var walked = new bool[columns * rows];
        var text = new StringBuilder();
        var corners = 0;
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                // Every loop, also around a hole, has an edge with the mask just below.
                if (walked[(y * columns) + x] || !Inside(x, y) || Inside(x, y - 1))
                {
                    continue;
                }

                text.Append(CultureInfo.InvariantCulture, $"M{Left(x)} {Top(y)}");
                var (px, py, direction) = (x, y, 0);
                do
                {
                    var next = direction;
                    while (next == direction)
                    {
                        if (direction == 0)
                        {
                            walked[(py * columns) + px] = true;
                        }

                        (px, py) = (px + Steps[direction].X, py + Steps[direction].Y);
                        var (right, left) = (AheadRight[direction], AheadLeft[direction]);
                        next = !Inside(px + right.X, py + right.Y) ? (direction + 1) % 4
                            : Inside(px + left.X, py + left.Y) ? (direction + 3) % 4
                            : direction;
                    }

                    text.Append(CultureInfo.InvariantCulture, $"L{Left(px)} {Top(py)}");
                    direction = next;
                    if (++corners > MostCorners)
                    {
                        return null;
                    }
                }
                while ((px, py, direction) != (x, y, 0));

                text.Append('Z');
            }
        }

        return text.ToString();

        int Left(int x) => Math.Min(bounds.Right, bounds.X + (x * step));

        int Top(int y) => Math.Min(bounds.Bottom, bounds.Y + (y * step));
    }
}
