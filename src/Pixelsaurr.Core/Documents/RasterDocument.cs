using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Core.Documents;

/// <summary>
/// Metadata kept from the imported file so export can preserve it. Pixels are converted to sRGB on import,
/// so the source ICC profile is deliberately not kept.
/// </summary>
public sealed record ImageMetadata(byte[]? Exif, byte[]? Xmp)
{
    public bool IsEmpty => Exif is null && Xmp is null;
}

public sealed class RasterDocument : Document
{
    private int _width;
    private int _height;
    private RasterSelection? _selection;

    public RasterDocument(string title, int width, int height)
        : base(title)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        _width = width;
        _height = height;
    }

    /// <summary>Raised after what an item shows changed in place inside <c>Rect</c>: its pixels, or what it hides.</summary>
    public event EventHandler<PixelsChangedEventArgs>? PixelsChanged;

    /// <summary>Raised once after layers and folders were added, taken away, replaced or put in another order.</summary>
    public event EventHandler? Arranged;

    public override DocumentKind Kind => DocumentKind.Raster;

    public int Width => _width;

    public int Height => _height;

    public TileGrid Grid => new(_width, _height);

    /// <summary>Active selection, or null when nothing is selected (tools then act on the whole layer).</summary>
    public RasterSelection? Selection
    {
        get => _selection;
        set => SetProperty(ref _selection, value);
    }

    /// <summary>Image file this document was imported from (suggests the export name); not saved in the project.</summary>
    public string? SourceFile { get; set; }

    /// <summary>EXIF / XMP of the source file, if any.</summary>
    public ImageMetadata? Metadata { get; set; }

    /// <summary>The pixels of a layer were changed in place.</summary>
    /// <param name="version">When they went back to what they were, the <see cref="PixelBuffer.Version"/> they had.</param>
    public void NotifyPixelsChanged(RasterLayer layer, PixelRect rect, long? version = null)
    {
        ArgumentNullException.ThrowIfNull(layer);
        layer.Pixels.MarkPainted(rect);
        layer.Pixels.Version = version ?? ContentVersion.Next();
        PixelsChanged?.Invoke(this, new PixelsChangedEventArgs(layer, rect));
    }

    /// <summary>What a layer or folder hides was changed in place.</summary>
    public void NotifyMaskChanged(RasterItem item, PixelRect rect, long? version = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Mask is { } mask)
        {
            mask.Version = version ?? ContentVersion.Next();
        }

        PixelsChanged?.Invoke(this, new PixelsChangedEventArgs(item, rect));
    }

    /// <summary>Layers and folders, bottom to top: the first one is drawn first.</summary>
    public IReadOnlyList<LayerNode> Tree { get; private set; } = [];

    /// <summary>Every layer, also those inside folders, bottom to top.</summary>
    public IReadOnlyList<RasterLayer> Layers { get; private set; } = [];

    /// <summary>Puts an item on top of everything. For documents being built: it is not an undo step.</summary>
    public void Add(RasterItem item) => Arrange([.. Tree, new LayerNode(item)], _width, _height);

    /// <summary>Replaces layers, folders and canvas size in one step (used by <see cref="ReplaceLayersCommand"/>).</summary>
    public void Arrange(IReadOnlyList<LayerNode> tree, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(tree);
        RasterLayer[] layers = [.. tree.Layers()];
        if (layers.Any(l => l.Pixels.Width != width || l.Pixels.Height != height))
        {
            throw new ArgumentException("Every layer must match the canvas size.", nameof(tree));
        }

        var sizeChanged = width != _width || height != _height;
        if (sizeChanged)
        {
            Selection = null;
        }

        _width = width;
        _height = height;
        if (sizeChanged)
        {
            OnPropertyChanged(nameof(Width));
            OnPropertyChanged(nameof(Height));
            OnPropertyChanged(nameof(Grid));
        }

        Tree = tree;
        Layers = layers;
        Arranged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Creates a document with one background layer filled with <paramref name="background"/> (straight BGRA), or transparent.</summary>
    public static RasterDocument CreateBlank(string title, int width, int height, string backgroundLayerName, (byte B, byte G, byte R, byte A)? background)
    {
        var document = new RasterDocument(title, width, height);
        var pixels = new PixelBuffer(width, height);
        if (background is { } color)
        {
            pixels.Fill(color.B, color.G, color.R, color.A);
        }

        document.Add(new RasterLayer(backgroundLayerName, pixels));
        return document;
    }
}

public sealed class PixelsChangedEventArgs(RasterItem item, PixelRect rect) : EventArgs
{
    public RasterItem Item => item;

    public PixelRect Rect => rect;
}
