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

/// <summary>A row of the layers panel: a layer, or a folder with layers inside.</summary>
public abstract partial class RasterItem : ObservableObject
{
    protected RasterItem(string name)
    {
        Name = name;
    }

    /// <summary>The same for the versions of an item before and after a change that replaces it, so it can be followed.</summary>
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

    /// <summary>What is hidden without being erased, of the size of the canvas; null when all is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMask))]
    public partial LayerMask? Mask { get; set; }

    public bool HasMask => Mask is not null;

    /// <summary>False to see everything for a moment, without losing the mask.</summary>
    [ObservableProperty]
    public partial bool IsMaskOn { get; set; } = true;

    /// <summary>What <see cref="Mask"/> was before being transformed; null when it is as it was made.</summary>
    public MaskSource? MaskSource
    {
        get => field?.IsOf(Mask) == true ? field : null;
        set;
    }
}

public sealed partial class RasterLayer : RasterItem
{
    public RasterLayer(string name, PixelBuffer pixels)
        : base(name)
    {
        Pixels = pixels;
    }

    /// <summary>What the canvas shows; always of its size.</summary>
    public PixelBuffer Pixels { get; }

    /// <summary>What the layer has beyond the canvas after being moved, never over it. Tools do not reach it.</summary>
    public IReadOnlyList<LayerPiece> Outside { get; set; } = [];

    /// <summary>Shadow and outline; null when it has neither.</summary>
    [ObservableProperty]
    public partial LayerEffects? Effects { get; set; }

    /// <summary>What it was before being transformed; null when it is as it was made or painted.</summary>
    public LayerSource? Source
    {
        get => field?.IsOf(this) == true ? field : null;
        set;
    }

    public IEnumerable<PixelBuffer> Buffers => Outside.Select(p => p.Pixels).Prepend(Pixels);

    /// <summary>The layer after a change: with the same identity and properties, and other pixels.</summary>
    public RasterLayer WithPixels(PixelBuffer pixels, IReadOnlyList<LayerPiece> outside, LayerMask? mask) => Copy(Id, Name, pixels, outside, mask);

    /// <summary>Another layer, with the same properties.</summary>
    public RasterLayer Another(string name, PixelBuffer pixels, IReadOnlyList<LayerPiece> outside, LayerMask? mask) => Copy(Guid.NewGuid(), name, pixels, outside, mask);

    private RasterLayer Copy(Guid id, string name, PixelBuffer pixels, IReadOnlyList<LayerPiece> outside, LayerMask? mask) => new(name, pixels)
    {
        Id = id,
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
/// Keeps layers together. What it is set to (visible, locked, opacity, blend mode, what it hides) counts for everything
/// inside; what is inside is in the tree of the document.
/// </summary>
public sealed partial class RasterFolder(string name) : RasterItem(name)
{
    /// <summary>Folded in the panel. Not an undo step.</summary>
    [ObservableProperty]
    public partial bool IsCollapsed { get; set; }

    /// <summary>The folder after a change: with the same identity and properties, and another mask.</summary>
    public RasterFolder WithMask(LayerMask? mask) => Copy(Id, Name, mask);

    /// <summary>Another folder, with the same properties.</summary>
    public RasterFolder Another(string name) => Copy(Guid.NewGuid(), name, Mask?.Clone());

    private RasterFolder Copy(Guid id, string name, LayerMask? mask) => new(name)
    {
        Id = id,
        Mask = mask,
        IsMaskOn = IsMaskOn,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        Opacity = Opacity,
        BlendMode = BlendMode,
        IsCollapsed = IsCollapsed,
    };
}
