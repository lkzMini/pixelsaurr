using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Core.Documents;

public enum BlendMode
{
    Normal,
    Multiply,
    Screen,
    Overlay,
    Darken,
    Lighten,
}

public sealed partial class RasterLayer : ObservableObject
{
    public RasterLayer(string name, PixelBuffer pixels)
    {
        Name = name;
        Pixels = pixels;
    }

    public Guid Id { get; init; } = Guid.NewGuid();

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLocked { get; set; }

    /// <summary>0 to 1.</summary>
    [ObservableProperty]
    public partial double Opacity { get; set; } = 1;

    [ObservableProperty]
    public partial BlendMode BlendMode { get; set; }

    /// <summary>What the canvas shows; always of its size.</summary>
    public PixelBuffer Pixels { get; }

    /// <summary>What the layer has beyond the canvas after being moved, never over it. Tools do not reach it.</summary>
    public IReadOnlyList<LayerPiece> Outside { get; set; } = [];

    /// <summary>What of <see cref="Pixels"/> is hidden without being erased, of the same size; null when all is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMask))]
    public partial LayerMask? Mask { get; set; }

    public bool HasMask => Mask is not null;

    /// <summary>False to see the whole layer for a moment, without losing the mask.</summary>
    [ObservableProperty]
    public partial bool IsMaskOn { get; set; } = true;

    /// <summary>Shadow and outline; null when it has neither.</summary>
    [ObservableProperty]
    public partial LayerEffects? Effects { get; set; }

    public IEnumerable<PixelBuffer> Buffers => Outside.Select(p => p.Pixels).Prepend(Pixels);

    /// <summary>New layer with the same properties and other pixels (for transforms that create new layers).</summary>
    public RasterLayer WithPixels(PixelBuffer pixels, IReadOnlyList<LayerPiece> outside, LayerMask? mask, string? name = null) => new(name ?? Name, pixels)
    {
        Outside = outside,
        Mask = mask,
        IsMaskOn = IsMaskOn,
        Effects = Effects,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        Opacity = Opacity,
        BlendMode = BlendMode,
    };
}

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

    /// <summary>Raised after pixels of <c>Layer</c> changed in place inside <c>Rect</c>.</summary>
    public event EventHandler<PixelsChangedEventArgs>? PixelsChanged;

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

    public void NotifyPixelsChanged(RasterLayer layer, PixelRect rect) => PixelsChanged?.Invoke(this, new PixelsChangedEventArgs(layer, rect));

    /// <summary>Replaces the layer stack and canvas size in one step (used by <see cref="ReplaceLayersCommand"/>).</summary>
    public void ReplaceLayers(IReadOnlyList<RasterLayer> layers, int width, int height)
    {
        if (layers.Any(l => l.Pixels.Width != width || l.Pixels.Height != height))
        {
            throw new ArgumentException("Every layer must match the canvas size.", nameof(layers));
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

        Layers.Clear();
        foreach (var layer in layers)
        {
            Layers.Add(layer);
        }
    }

    /// <summary>Bottom to top: index 0 is drawn first.</summary>
    public ObservableCollection<RasterLayer> Layers { get; } = [];

    /// <summary>Creates a document with one background layer filled with <paramref name="background"/> (straight BGRA), or transparent.</summary>
    public static RasterDocument CreateBlank(string title, int width, int height, string backgroundLayerName, (byte B, byte G, byte R, byte A)? background)
    {
        var document = new RasterDocument(title, width, height);
        var pixels = new PixelBuffer(width, height);
        if (background is { } color)
        {
            pixels.Fill(color.B, color.G, color.R, color.A);
        }

        document.Layers.Add(new RasterLayer(backgroundLayerName, pixels));
        return document;
    }
}

public sealed class PixelsChangedEventArgs(RasterLayer layer, PixelRect rect) : EventArgs
{
    public RasterLayer Layer => layer;

    public PixelRect Rect => rect;
}
