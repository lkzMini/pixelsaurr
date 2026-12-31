namespace Pixelsaurr.Imaging;

public enum BrushKind
{
    HardRound,
    SoftRound,
    Pencil,
    Ink,
    Airbrush,
    Marker,
    Charcoal,
    Watercolor,
    Oil,
    Spray,
    Smudge,
}

/// <summary>What a brush starts with when it is picked: size in pixels, hardness and opacity in percent.</summary>
public sealed record BrushDefaults(double Size, double Hardness, double Opacity)
{
    public static BrushDefaults Of(BrushKind kind) => kind switch
    {
        BrushKind.SoftRound => new(60, 0, 100),
        BrushKind.Pencil => new(4, 80, 100),
        BrushKind.Ink => new(12, 100, 100),
        BrushKind.Airbrush => new(80, 0, 100),
        BrushKind.Marker => new(28, 100, 60),
        BrushKind.Charcoal => new(36, 40, 90),
        BrushKind.Watercolor => new(60, 50, 60),
        BrushKind.Oil => new(40, 90, 100),
        BrushKind.Spray => new(70, 100, 100),
        BrushKind.Smudge => new(40, 40, 85),
        _ => new(20, 100, 100),
    };
}
