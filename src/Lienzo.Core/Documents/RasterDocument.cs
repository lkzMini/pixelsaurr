using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Lienzo.Core.Documents;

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

    public PixelBuffer Pixels { get; set; }
}

public sealed class RasterDocument : Document
{
    public RasterDocument(string title, int width, int height)
        : base(title)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        Width = width;
        Height = height;
    }

    public override DocumentKind Kind => DocumentKind.Raster;

    public int Width { get; }

    public int Height { get; }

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
