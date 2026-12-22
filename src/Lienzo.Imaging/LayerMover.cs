using System.Runtime.CompilerServices;
using Lienzo.Core.Documents;
using Lienzo.Core.Raster;

namespace Lienzo.Imaging;

/// <param name="Origin">What was moved first; the same for every step of one series of moves.</param>
public sealed record MovedContent(PixelBuffer Pixels, RasterSelection? Selection, object Origin);

/// <summary>
/// Moves a layer or its selected pixels. While the same content keeps being moved, every step starts again from
/// the pixels before the first one, so what went over the edge comes back and what was underneath is not erased.
/// </summary>
public sealed class LayerMover
{
    private readonly ConditionalWeakTable<PixelBuffer, Series> _series = [];

    private sealed record Series(PixelBuffer Pixels, RasterSelection? Selection, int Dx, int Dy, RasterSelection? Moved);

    public MovedContent Move(PixelBuffer source, RasterSelection? selection, int dx, int dy)
    {
        ArgumentNullException.ThrowIfNull(source);
        var (pixels, original) = (source, selection);
        if (_series.TryGetValue(source, out var last) && ReferenceEquals(last.Moved, selection))
        {
            (pixels, original, dx, dy) = (last.Pixels, last.Selection, last.Dx + dx, last.Dy + dy);
        }

        var result = original is null
            ? RasterTransforms.Reframe(pixels, pixels.Width, pixels.Height, dx, dy)
            : RasterOps.MoveSelected(pixels, original, dx, dy);
        var moved = original is null ? null : Selections.Translate(original, dx, dy, pixels.Width, pixels.Height);
        if (original is null || moved is not null)
        {
            _series.Add(result, new Series(pixels, original, dx, dy, moved));
        }

        return new MovedContent(result, moved, pixels);
    }

    /// <summary>The pixels were edited: the next move starts from them.</summary>
    public void Forget(PixelBuffer pixels) => _series.Remove(pixels);
}
