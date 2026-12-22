using System.Runtime.CompilerServices;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <param name="Outside">What the layer has beyond the canvas after the move.</param>
/// <param name="Origin">What was moved first; the same for every step of one series of moves.</param>
public sealed record MovedContent(PixelBuffer Pixels, IReadOnlyList<LayerPiece> Outside, RasterSelection? Selection, object Origin);

/// <summary>
/// Moves a layer or its selected pixels. While the same content keeps being moved, every step starts again from
/// the pixels before the first one, so what was underneath selected pixels is not erased.
/// </summary>
public sealed class LayerMover
{
    private readonly ConditionalWeakTable<PixelBuffer, Series> _series = [];

    private sealed record Series(
        PixelBuffer Pixels, IReadOnlyList<LayerPiece> Outside, RasterSelection? Selection, int Dx, int Dy,
        IReadOnlyList<LayerPiece> MovedOutside, RasterSelection? MovedSelection);

    public MovedContent Move(PixelBuffer source, IReadOnlyList<LayerPiece> outside, RasterSelection? selection, int dx, int dy)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(outside);
        var (pixels, pieces, original) = (source, outside, selection);
        if (_series.TryGetValue(source, out var last) && ReferenceEquals(last.MovedSelection, selection) && ReferenceEquals(last.MovedOutside, outside))
        {
            (pixels, pieces, original, dx, dy) = (last.Pixels, last.Outside, last.Selection, last.Dx + dx, last.Dy + dy);
        }

        var (width, height) = (pixels.Width, pixels.Height);
        PixelBuffer result;
        List<LayerState> content;
        if (original is null)
        {
            content = [.. LayerPieces.Plain(pixels, pieces, dx, dy)];
            result = Compositor.Flatten(content, width, height);
        }
        else
        {
            content = [.. pieces.Select(p => LayerPieces.Plain(p.Pixels, p.X, p.Y))];
            if (RasterOps.Extract(pixels, original) is var (lifted, x, y))
            {
                content.Add(LayerPieces.Plain(lifted, x + dx, y + dy));
            }

            result = RasterOps.MoveSelected(pixels, original, dx, dy);
        }

        var movedOutside = LayerPieces.Outside(content, width, height);
        var moved = original is null ? null : Selections.Translate(original, dx, dy, width, height);
        if (original is null || moved is not null)
        {
            _series.Add(result, new Series(pixels, pieces, original, dx, dy, movedOutside, moved));
        }

        return new MovedContent(result, movedOutside, moved, pixels);
    }

    /// <summary>The pixels were edited: the next move starts from them.</summary>
    public void Forget(PixelBuffer pixels) => _series.Remove(pixels);
}
