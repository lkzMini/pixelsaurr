using Avalonia;
using Pixelsaurr.App.Services;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        OnnxTelemetry.TurnOff();
        if (args.Contains(SelfCheck.Argument))
        {
            return SelfCheck.RunAsync(Console.Out).GetAwaiter().GetResult();
        }

        // The installer asks for the program to be closed while this exists (packaging/windows/installer.iss).
        using var running = OperatingSystem.IsWindows() ? new Mutex(false, "Pixelsaurr.Running") : null;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
