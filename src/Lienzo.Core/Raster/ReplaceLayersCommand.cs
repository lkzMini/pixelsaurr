using Lienzo.Core.Commands;
using Lienzo.Core.Documents;

namespace Lienzo.Core.Raster;

/// <summary>
/// Swaps the whole layer stack (and optionally the canvas size): merge down, flatten, resize,
/// canvas size, rotate, flip, crop. The new layers are new objects, so undo only swaps lists.
/// </summary>
public sealed class ReplaceLayersCommand : IUndoableCommand
{
    private readonly RasterDocument _document;
    private readonly RasterLayer[] _before;
    private readonly RasterLayer[] _after;
    private readonly (int Width, int Height) _sizeBefore;
    private readonly (int Width, int Height) _sizeAfter;

    public ReplaceLayersCommand(RasterDocument document, IReadOnlyList<RasterLayer> after, int width, int height, string description)
    {
        _document = document;
        _before = [.. document.Layers];
        _after = [.. after];
        _sizeBefore = (document.Width, document.Height);
        _sizeAfter = (width, height);
        Description = description;
        var kept = _before.Select(l => l.Pixels).ToHashSet();
        EstimatedBytes = _after.Where(l => !kept.Contains(l.Pixels)).Sum(l => l.Pixels.ByteCount);
    }

    public string Description { get; }

    public long EstimatedBytes { get; }

    public void Execute() => _document.ReplaceLayers(_after, _sizeAfter.Width, _sizeAfter.Height);

    public void Undo() => _document.ReplaceLayers(_before, _sizeBefore.Width, _sizeBefore.Height);
}
