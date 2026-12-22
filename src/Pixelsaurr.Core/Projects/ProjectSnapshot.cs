using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Projects;

/// <summary>
/// An immutable copy of a document taken on the UI thread, so the slow part of saving
/// (PNG encoding, compression, disk I/O) can run in the background while editing continues.
/// </summary>
public sealed class ProjectSnapshot
{
    internal ProjectSnapshot(Guid documentId, DocumentKind kind, string title, long historyVersion, Func<string?, ProjectManifest> buildManifest, IReadOnlyDictionary<string, PixelBuffer> layerImages, IReadOnlyDictionary<string, string> embeddedFiles, IReadOnlyDictionary<string, byte[]>? rawFiles = null)
    {
        DocumentId = documentId;
        Kind = kind;
        Title = title;
        HistoryVersion = historyVersion;
        BuildManifest = buildManifest;
        LayerImages = layerImages;
        EmbeddedFiles = embeddedFiles;
        RawFiles = rawFiles ?? new Dictionary<string, byte[]>();
    }

    public Guid DocumentId { get; }

    public DocumentKind Kind { get; }

    public string Title { get; }

    /// <summary><see cref="Commands.UndoHistory.Version"/> at the moment of the snapshot.</summary>
    public long HistoryVersion { get; }

    /// <summary>Builds the manifest given the folder of the destination file (for relative media paths).</summary>
    internal Func<string?, ProjectManifest> BuildManifest { get; }

    /// <summary>Zip entry name → pixels (cloned).</summary>
    internal IReadOnlyDictionary<string, PixelBuffer> LayerImages { get; }

    /// <summary>Zip entry name → file on disk to copy in.</summary>
    internal IReadOnlyDictionary<string, string> EmbeddedFiles { get; }

    /// <summary>Zip entry name → bytes stored as they are (placed images of an illustration).</summary>
    internal IReadOnlyDictionary<string, byte[]> RawFiles { get; }
}
