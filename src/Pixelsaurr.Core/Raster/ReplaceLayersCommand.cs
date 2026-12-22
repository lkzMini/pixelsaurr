using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

/// <summary>
/// Swaps the whole layer stack (and optionally the canvas size): merge down, flatten, resize,
/// canvas size, rotate, flip, crop, move. The new layers are new objects, so undo only swaps lists.
/// </summary>
public sealed class ReplaceLayersCommand : IMergeableCommand
{
    private readonly RasterDocument _document;
    private readonly RasterLayer[] _before;
    private readonly RasterSelection? _selectionBefore;
    private readonly (int Width, int Height) _sizeBefore;
    private readonly (int Width, int Height) _sizeAfter;
    private RasterLayer[] _after;
    private RasterSelection? _selectionAfter;

    public ReplaceLayersCommand(RasterDocument document, IReadOnlyList<RasterLayer> after, int width, int height, string description)
    {
        _document = document;
        _before = [.. document.Layers];
        _after = [.. after];
        _sizeBefore = (document.Width, document.Height);
        _sizeAfter = (width, height);
        _selectionBefore = document.Selection;
        _selectionAfter = _sizeBefore == _sizeAfter ? _selectionBefore : null;
        Description = description;
    }

    public string Description { get; }

    /// <summary>What is selected afterwards. Unless given, a change that keeps the canvas size keeps the selection.</summary>
    public RasterSelection? SelectionAfter
    {
        init => _selectionAfter = value;
    }

    /// <summary>Consecutive commands with the same key (nudging one thing with the arrows) are one undo step.</summary>
    public object? MergeKey { get; init; }

    public long EstimatedBytes
    {
        get
        {
            var kept = _before.SelectMany(l => l.Buffers).ToHashSet();
            var keptMasks = _before.Select(l => l.Mask).ToHashSet();
            return _after.SelectMany(l => l.Buffers).Where(b => !kept.Contains(b)).Sum(b => b.ByteCount)
                + _after.Select(l => l.Mask).Where(m => !keptMasks.Contains(m)).Sum(m => m?.Coverage.LongLength ?? 0);
        }
    }

    public void Execute() => Apply(_after, _sizeAfter, _selectionAfter);

    public void Undo() => Apply(_before, _sizeBefore, _selectionBefore);

    public bool TryMerge(IUndoableCommand following)
    {
        if (following is not ReplaceLayersCommand other || MergeKey is null || !ReferenceEquals(other.MergeKey, MergeKey))
        {
            return false;
        }

        _after = other._after;
        _selectionAfter = other._selectionAfter;
        return true;
    }

    private void Apply(RasterLayer[] layers, (int Width, int Height) size, RasterSelection? selection)
    {
        _document.ReplaceLayers(layers, size.Width, size.Height);
        _document.Selection = selection;
    }
}
