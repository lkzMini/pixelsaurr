using Avalonia;
using Avalonia.Styling;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.App.Services;

public static class ThemeService
{
    public static void Apply(AppTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme == AppTheme.Light ? ThemeVariant.Light : ThemeVariant.Dark;
        }
    }
}
