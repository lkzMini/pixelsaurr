using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Lienzo.Core.Documents;

/// <summary>Straight (non-premultiplied) RGBA color.</summary>
public readonly record struct RgbaColor(byte R, byte G, byte B, byte A = 255)
{
    public static RgbaColor Black => new(0, 0, 0);

    public static RgbaColor White => new(255, 255, 255);

    public static RgbaColor Transparent => new(0, 0, 0, 0);

    public string ToHex() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{R:X2}{G:X2}{B:X2}{A:X2}";

    public static RgbaColor FromHex(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var value = hex.TrimStart('#');
        if (value.Length is not (6 or 8))
        {
            throw new FormatException($"Invalid color '{hex}'.");
        }

        byte Part(int index) => byte.Parse(value.AsSpan(index * 2, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        return new RgbaColor(Part(0), Part(1), Part(2), value.Length == 8 ? Part(3) : (byte)255);
    }
}

public sealed record Artboard(string Preset, double Width, double Height)
{
    public static readonly IReadOnlyList<Artboard> Presets =
    [
        new("A4", 595.28, 841.89),
        new("Letter", 612, 792),
        new("1080x1080", 1080, 1080),
        new("1920x1080", 1920, 1080),
    ];
}

/// <summary>Base for objects in the vector scene tree.</summary>
public abstract partial class VectorNode : ObservableObject
{
    protected VectorNode(string name)
    {
        Name = name;
    }

    public Guid Id { get; init; } = Guid.NewGuid();

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLocked { get; set; }

    [ObservableProperty]
    public partial double Opacity { get; set; } = 1;
}

/// <summary>A group or a top-level layer of the illustration.</summary>
public sealed class VectorGroup(string name) : VectorNode(name)
{
    public ObservableCollection<VectorNode> Children { get; } = [];
}

/// <summary>
/// A filled and/or stroked path. Geometry is kept as SVG path data so Core stays independent of Skia;
/// Lienzo.Vector parses it into SKPath.
/// </summary>
public sealed partial class VectorShape(string name, string pathData) : VectorNode(name)
{
    [ObservableProperty]
    public partial string PathData { get; set; } = pathData;

    [ObservableProperty]
    public partial RgbaColor? Fill { get; set; }

    [ObservableProperty]
    public partial RgbaColor? Stroke { get; set; }

    [ObservableProperty]
    public partial double StrokeWidth { get; set; } = 1;
}

public sealed class VectorDocument : Document
{
    public VectorDocument(string title, Artboard artboard)
        : base(title)
    {
        Artboard = artboard;
    }

    public override DocumentKind Kind => DocumentKind.Vector;

    public Artboard Artboard { get; }

    /// <summary>Top-level layers, bottom to top.</summary>
    public ObservableCollection<VectorGroup> Layers { get; } = [];

    public static VectorDocument CreateBlank(string title, Artboard artboard, string firstLayerName)
    {
        var document = new VectorDocument(title, artboard);
        document.Layers.Add(new VectorGroup(firstLayerName));
        return document;
    }
}
