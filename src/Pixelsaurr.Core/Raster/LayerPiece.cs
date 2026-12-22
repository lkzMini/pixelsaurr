using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

/// <summary>
/// Part of a layer that is outside the canvas, at (<paramref name="X"/>, <paramref name="Y"/>) of it. Its pixels never
/// change, so layers, undo steps and saving share them (docs/DECISIONS.md D-049).
/// </summary>
public sealed record LayerPiece(PixelBuffer Pixels, int X, int Y);

/// <summary>Undo step for a change of what a layer has outside the canvas, already done.</summary>
public sealed class SetOutsideCommand(RasterLayer layer, IReadOnlyList<LayerPiece> before, IReadOnlyList<LayerPiece> after, string description) : IUndoableCommand
{
    public string Description => description;

    public long EstimatedBytes => before.Concat(after).Sum(p => p.Pixels.ByteCount);

    public void Execute() => layer.Outside = after;

    public void Undo() => layer.Outside = before;
}
