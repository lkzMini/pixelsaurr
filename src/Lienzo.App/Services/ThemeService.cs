using Avalonia;
using Avalonia.Styling;
using Lienzo.Core.Settings;

namespace Lienzo.App.Services;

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
