using Avalonia;
using Pixelsaurr.App.Services;

namespace Pixelsaurr.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        args.Contains(SelfCheck.Argument)
            ? SelfCheck.RunAsync(Console.Out).GetAwaiter().GetResult()
            : BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
