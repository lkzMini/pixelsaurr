using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.Services;

/// <summary>What Copy and Paste carry: a picture any program understands and, inside Pixelsaurr, where it came from.</summary>
/// <param name="Position">Top left corner in the document it was copied from; null when it comes from another program.</param>
/// <param name="Objects">The objects of an illustration, so pasting them in another one keeps them editable.</param>
public sealed record ClipboardContent(PixelBuffer? Picture, (int X, int Y)? Position = null, CopiedObjects? Objects = null);

/// <param name="Images">Embedded pictures the objects use, by id.</param>
public sealed record CopiedObjects(IReadOnlyList<Core.Vector.VectorNode> Nodes, IReadOnlyDictionary<string, byte[]> Images);
