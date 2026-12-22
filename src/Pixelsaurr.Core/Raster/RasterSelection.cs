using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

/// <summary>
/// A selection: an 8-bit coverage mask (antialiased edges) plus its outline as SVG path data for display.
/// Immutable; every change produces a new selection so undo only swaps references.
/// </summary>
public sealed class RasterSelection
{
    public RasterSelection(int width, int height, byte[] mask, PixelRect bounds, string outline)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (mask.Length != width * height)
        {
            throw new ArgumentException("Mask size does not match.", nameof(mask));
        }

        Width = width;
        Height = height;
        Mask = mask;
        Bounds = bounds;
        Outline = outline;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>One byte per pixel, 0 = not selected, 255 = fully selected.</summary>
    public byte[] Mask { get; }

    /// <summary>Smallest rectangle containing every selected pixel.</summary>
    public PixelRect Bounds { get; }

    /// <summary>SVG path data of the outline, in image pixels.</summary>
    public string Outline { get; }

    public bool IsEmpty => Bounds.IsEmpty;

    public byte At(int x, int y) => Mask[(y * Width) + x];

    /// <summary>Bounds of the non-zero mask pixels.</summary>
    public static PixelRect ComputeBounds(byte[] mask, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
        {
            var row = mask.AsSpan(y * width, width);
            var first = row.IndexOfAnyExcept((byte)0);
            if (first < 0)
            {
                continue;
            }

            var last = row.LastIndexOfAnyExcept((byte)0);
            left = Math.Min(left, first);
            right = Math.Max(right, last);
            top = Math.Min(top, y);
            bottom = y;
        }

        return right < 0 ? PixelRect.Empty : PixelRect.FromEdges(left, top, right + 1, bottom + 1);
    }
}

/// <summary>Undo step for selection changes (select, deselect, invert…).</summary>
public sealed class SetSelectionCommand(RasterDocument document, RasterSelection? selection, string description) : IUndoableCommand
{
    private readonly RasterSelection? _before = document.Selection;

    public string Description => description;

    public long EstimatedBytes => selection?.Mask.LongLength ?? 0;

    public void Execute() => document.Selection = selection;

    public void Undo() => document.Selection = _before;
}
