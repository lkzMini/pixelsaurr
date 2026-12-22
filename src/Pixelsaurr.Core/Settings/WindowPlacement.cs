using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Core.Settings;

/// <summary>Part of a monitor that windows can use, in physical pixels, and its scale (1.5 = 150 %).</summary>
public sealed record ScreenArea(PixelRect WorkingArea, double Scaling, bool IsPrimary);

/// <summary>
/// Where the main window was. The position is in physical pixels and the size in units that do not depend on the scale,
/// like the window itself. A maximized window keeps the size it goes back to.
/// </summary>
public sealed record WindowPlacement(int X, int Y, double Width, double Height, bool IsMaximized)
{
    private const double TitleBar = 32;

    /// <summary>Windows counts an invisible frame of about this size as part of the window.</summary>
    private const double InvisibleFrame = 8;

    public bool IsValid => Width is >= 1 and <= 100_000 && Height is >= 1 and <= 100_000 && Math.Abs((long)X) <= 1_000_000 && Math.Abs((long)Y) <= 1_000_000;

    /// <summary>
    /// The same place when all of it is still on a screen. Otherwise (a monitor that is gone, another resolution or
    /// scale) the nearest place where the whole window can be seen, smaller if it does not fit.
    /// </summary>
    public WindowPlacement FitTo(IReadOnlyList<ScreenArea> screens, double minWidth, double minHeight)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (screens.Count == 0)
        {
            return this;
        }

        var screen = screens.MaxBy(s => Bounds(s.Scaling).Intersect(s.WorkingArea).Area)!;
        var isSomewhere = !Bounds(screen.Scaling).Intersect(screen.WorkingArea).IsEmpty;
        if (!isSomewhere)
        {
            screen = screens.FirstOrDefault(s => s.IsPrimary) ?? screens[0];
        }

        var (area, scale) = (screen.WorkingArea, screen.Scaling);
        var frame = (int)Math.Ceiling(InvisibleFrame * scale);
        var bounds = Bounds(scale);
        var seen = PixelRect.FromEdges(bounds.X + frame, bounds.Y, bounds.Right - frame, bounds.Bottom - frame);
        if (screens.Sum(s => seen.Intersect(s.WorkingArea).Area) >= seen.Area * 0.99)
        {
            return this;
        }

        var fitted = this with
        {
            Width = Math.Max(minWidth, Math.Min(Width, Math.Floor(area.Width / scale))),
            Height = Math.Max(minHeight, Math.Min(Height, Math.Floor(area.Height / scale) - TitleBar)),
        };
        bounds = fitted.Bounds(scale);
        return isSomewhere
            ? fitted with { X = Inside(X, bounds.Width, area.X, area.Right), Y = Inside(Y, bounds.Height, area.Y, area.Bottom) }
            : fitted with { X = area.X + Math.Max(0, (area.Width - bounds.Width) / 2), Y = area.Y + Math.Max(0, (area.Height - bounds.Height) / 2) };
    }

    private PixelRect Bounds(double scale) => new(X, Y, (int)Math.Ceiling(Width * scale), (int)Math.Ceiling((Height + TitleBar) * scale));

    /// <summary>The title bar matters most: what does not fit is left out on the right or at the bottom.</summary>
    private static int Inside(int start, int size, int from, int to) => Math.Max(from, Math.Min(start, to - size));
}
