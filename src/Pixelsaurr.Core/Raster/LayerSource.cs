using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.Core.Raster;

/// <summary>
/// The pixels a layer had before it was scaled or turned, and where they go. Every transform starts from them again, so
/// making a layer small and large again loses nothing (docs/DECISIONS.md D-061). They count while the layer is as it
/// was placed: painting on it makes them old, and undoing that makes them good again.
/// </summary>
/// <param name="Bounds">The part of <paramref name="Pixels"/> that has something.</param>
/// <param name="Place">Takes a point of <paramref name="Pixels"/> to the canvas.</param>
public sealed record LayerSource(PixelBuffer Pixels, PixelRect Bounds, Matrix2D Place)
{
    private long Version { get; init; }

    private IReadOnlyList<PixelBuffer> Outside { get; init; } = [];

    /// <summary>The same for a layer that shows it now, somewhere else.</summary>
    public LayerSource At(Matrix2D place, RasterLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return this with { Place = place, Version = layer.Pixels.Version, Outside = [.. layer.Outside.Select(p => p.Pixels)] };
    }

    public bool IsOf(RasterLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return layer.Pixels.Version == Version && layer.Outside.Select(p => p.Pixels).SequenceEqual(Outside);
    }
}

/// <summary>The same for what a layer or folder hides.</summary>
public sealed record MaskSource(LayerMask Mask, Matrix2D Place)
{
    private long Version { get; init; }

    public MaskSource At(Matrix2D place, LayerMask shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return this with { Place = place, Version = shown.Version };
    }

    public bool IsOf(LayerMask? shown) => shown?.Version == Version;
}

/// <summary>Undo step for giving a layer other pixels to be transformed from, already done.</summary>
public sealed class SetSourceCommand(RasterLayer layer, LayerSource? before, LayerSource? after, string description) : Commands.IUndoableCommand
{
    public string Description => description;

    public long EstimatedBytes => new[] { before?.Pixels, after?.Pixels }.OfType<PixelBuffer>().Distinct().Sum(p => p.ByteCount);

    public void Execute() => layer.Source = after;

    public void Undo() => layer.Source = before;
}
