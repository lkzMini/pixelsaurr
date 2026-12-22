using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

/// <param name="Opacity">0 to 1.</param>
/// <param name="Blur">Pixels that the edge takes to fade out.</param>
public sealed record ShadowEffect(RgbaColor Color, double Opacity, double OffsetX, double OffsetY, double Blur);

public sealed record OutlineEffect(RgbaColor Color, double Width);

/// <summary>What is drawn around the content of a layer without touching its pixels, so it follows every change (docs/DECISIONS.md D-054).</summary>
public sealed record LayerEffects(ShadowEffect? Shadow, OutlineEffect? Outline)
{
    private const double Largest = 500;

    /// <summary>How far from the content they can paint, in pixels.</summary>
    public int Reach() => (int)Math.Ceiling((Outline?.Width ?? 0) + 1
        + (Shadow is null ? 0 : (1.5 * Shadow.Blur) + Math.Max(Math.Abs(Shadow.OffsetX), Math.Abs(Shadow.OffsetY))));

    /// <summary>The same for an image <paramref name="factor"/> times as large. No size gets out of what can be drawn.</summary>
    public LayerEffects Scale(double factor)
    {
        double Size(double value) => double.IsFinite(value) ? Math.Clamp(value * factor, -Largest, Largest) : 0;
        return new LayerEffects(
            Shadow is null ? null : Shadow with { OffsetX = Size(Shadow.OffsetX), OffsetY = Size(Shadow.OffsetY), Blur = Math.Max(0, Size(Shadow.Blur)) },
            Outline is null ? null : Outline with { Width = Math.Max(0, Size(Outline.Width)) });
    }
}
