using Avalonia.Controls;
using Avalonia.Media;

namespace Pixelsaurr.App.Controls;

/// <summary>The theme brushes of Styles/Theme.axaml, for controls that draw themselves.</summary>
internal static class ThemeColors
{
    public static IBrush ThemeBrush(this Control control, string key) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;
}
