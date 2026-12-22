using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

/// <summary>
/// Part of a layer that is outside the canvas, at (<paramref name="X"/>, <paramref name="Y"/>) of it. Its pixels never
/// change, so layers, undo steps and saving share them (docs/DECISIONS.md D-049).
/// </summary>
/// <param name="Mask">What of it is hidden, of the size of <paramref name="Pixels"/>; null when all is shown.</param>
public sealed record LayerPiece(PixelBuffer Pixels, int X, int Y, LayerMask? Mask = null);

/// <summary>Undo step for a change of what a layer has outside the canvas, already done.</summary>
public sealed class SetOutsideCommand(RasterLayer layer, IReadOnlyList<LayerPiece> before, IReadOnlyList<LayerPiece> after, string description) : IUndoableCommand
{
    public string Description => description;

    public long EstimatedBytes => before.Concat(after).Select(p => p.Pixels).Distinct().Sum(p => p.ByteCount);

    public void Execute() => layer.Outside = after;

    public void Undo() => layer.Outside = before;
}
