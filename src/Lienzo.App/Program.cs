using Avalonia;
using Lienzo.App.Services;

namespace Lienzo.App;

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
