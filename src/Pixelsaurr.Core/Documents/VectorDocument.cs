using System.Text.Json.Serialization;
using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.Core.Documents;

/// <summary>Straight (non-premultiplied) RGBA color.</summary>
[JsonConverter(typeof(RgbaColorJsonConverter))]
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

public sealed class VectorDocument : Document
{
    public VectorDocument(string title, Artboard artboard)
        : base(title)
    {
        Artboard = artboard;
    }

    public override DocumentKind Kind => DocumentKind.Vector;

    public Artboard Artboard { get; }

    /// <summary>Invisible root whose children are the layers, bottom to top.</summary>
    public VectorGroup Root { get; } = new("root");

    public IList<VectorNode> Layers => Root.Children;

    public VectorGroup LayerAt(int index) => (VectorGroup)Layers[index];

    /// <summary>Encoded images (PNG/JPEG…) placed in the illustration, by <see cref="ImageGeometry.ImageId"/>.</summary>
    public Dictionary<string, byte[]> Images { get; } = [];

    /// <summary>Raised after any node's state or the tree changes (render caches listen to it).</summary>
    public event EventHandler? SceneChanged;

    public void NotifySceneChanged() => SceneChanged?.Invoke(this, EventArgs.Empty);

    public static VectorDocument CreateBlank(string title, Artboard artboard, string firstLayerName)
    {
        var document = new VectorDocument(title, artboard);
        document.Layers.Add(new VectorGroup(firstLayerName));
        return document;
    }

    public IEnumerable<VectorNode> AllNodes() => Root.Descendants();

    /// <summary>A copy that later edits do not touch, to read from another thread, and the counterparts in it of <paramref name="nodes"/>.</summary>
    public (VectorDocument Copy, IReadOnlyList<VectorNode> Nodes) Snapshot(IEnumerable<VectorNode> nodes)
    {
        var copy = new VectorDocument(Title, Artboard);
        foreach (var layer in Layers)
        {
            copy.Layers.Add(layer.CloneNode());
        }

        foreach (var (id, bytes) in Images)
        {
            copy.Images[id] = bytes;
        }

        var counterparts = AllNodes().Zip(copy.AllNodes()).ToDictionary(pair => pair.First, pair => pair.Second);
        return (copy, nodes.Select(n => counterparts[n]).ToList());
    }
}
