using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

/// <summary>
/// Swaps the whole arrangement of layers and folders (and optionally the canvas size): add, delete, order, group, merge down,
/// flatten, resize, canvas size, rotate, flip, crop, move. What changes is a new object, so undo only swaps trees.
/// </summary>
public sealed class ReplaceLayersCommand : IMergeableCommand
{
    private readonly RasterDocument _document;
    private readonly IReadOnlyList<LayerNode> _before;
    private readonly RasterSelection? _selectionBefore;
    private readonly (int Width, int Height) _sizeBefore;
    private readonly (int Width, int Height) _sizeAfter;
    private IReadOnlyList<LayerNode> _after;
    private RasterSelection? _selectionAfter;

    public ReplaceLayersCommand(RasterDocument document, IReadOnlyList<LayerNode> after, int width, int height, string description)
    {
        _document = document;
        _before = document.Tree;
        _after = after;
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
            var (before, after) = (Held(_before), Held(_after));
            return Math.Max(after.Except(before).Sum(Size), before.Except(after).Sum(Size));
        }
    }

    public void Execute() => Apply(_after, _sizeAfter, _selectionAfter);

    public void Undo() => Apply(_before, _sizeBefore, _selectionBefore);

    public bool TryMerge(IUndoableCommand following)
    {
        if (following is not ReplaceLayersCommand other || MergeKey is null || !Equals(other.MergeKey, MergeKey))
        {
            return false;
        }

        _after = other._after;
        _selectionAfter = other._selectionAfter;
        return true;
    }

    private static HashSet<object> Held(IReadOnlyList<LayerNode> tree) =>
        [
            .. tree.Layers().SelectMany(l => l.Buffers), .. tree.Layers().Select(l => l.Source?.Pixels).OfType<PixelBuffer>(),
            .. tree.All().SelectMany(n => new[] { n.Item.Mask, n.Item.MaskSource?.Mask }).OfType<LayerMask>(),
        ];

    private static long Size(object held) => held is PixelBuffer buffer ? buffer.Painted.Area * PixelBuffer.BytesPerPixel : ((LayerMask)held).Coverage.LongLength;

    private void Apply(IReadOnlyList<LayerNode> tree, (int Width, int Height) size, RasterSelection? selection)
    {
        _document.Arrange(tree, size.Width, size.Height);
        _document.Selection = selection;
    }
}
